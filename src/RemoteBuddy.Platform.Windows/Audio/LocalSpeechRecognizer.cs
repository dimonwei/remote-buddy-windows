// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text;

namespace RemoteBuddy.Platform.Windows.Audio;

/// <summary>
/// 本地语音识别引擎的配置。
/// </summary>
public sealed class LocalSpeechRecognizerOptions
{
    /// <summary>
    /// 模型所在目录。目录内应包含编码器、解码器、连接网络与词表四个文件。
    /// </summary>
    public required string ModelDirectory { get; init; }

    /// <summary>
    /// 推理线程数。实测 4 线程在本机已远超实时，无需占用显卡。
    /// </summary>
    public int NumThreads { get; init; } = 4;

    /// <summary>
    /// 热词列表。留空表示不启用热词。
    /// 启用热词会自动把解码方式切换为改进束搜索——贪心搜索不支持热词，这是引擎的硬限制。
    /// </summary>
    public IReadOnlyList<string> Hotwords { get; init; } = [];

    /// <summary>
    /// 热词提权分值。默认 1.5，通常 2 到 4 即可明显生效；过高会误伤正常语句。
    /// </summary>
    public float HotwordsScore { get; init; } = 3.0f;
}

/// <summary>
/// 本地语音识别引擎。
///
/// 负责把遥控器解码后的 16kHz 单声道 16 位音频整段转成文字。
/// 音频在会话期间累积，松手后一次性识别——不做边说边出字，
/// 因为流式上屏会抖动改字、分散注意力，且准确率更低。
/// </summary>
public sealed class LocalSpeechRecognizer : IDisposable
{
    private const string EncoderFile = "encoder-epoch-99-avg-1.int8.onnx";
    private const string DecoderFile = "decoder-epoch-99-avg-1.onnx";
    private const string JoinerFile = "joiner-epoch-99-avg-1.int8.onnx";
    private const string TokensFile = "tokens.txt";

    private readonly object _gate = new();
    private readonly List<float> _buffer = new(16000 * 30);
    private SherpaOnnx.OfflineRecognizer? _recognizer;
    private bool _disposed;

    public LocalSpeechRecognizer(LocalSpeechRecognizerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        string encoder = Path.Combine(options.ModelDirectory, EncoderFile);
        string decoder = Path.Combine(options.ModelDirectory, DecoderFile);
        string joiner = Path.Combine(options.ModelDirectory, JoinerFile);
        string tokens = Path.Combine(options.ModelDirectory, TokensFile);

        foreach (string required in new[] { encoder, decoder, joiner, tokens })
        {
            if (!File.Exists(required))
            {
                throw new FileNotFoundException($"模型文件缺失：{required}", required);
            }
        }

        var config = new SherpaOnnx.OfflineRecognizerConfig();
        config.ModelConfig.Transducer.Encoder = encoder;
        config.ModelConfig.Transducer.Decoder = decoder;
        config.ModelConfig.Transducer.Joiner = joiner;
        config.ModelConfig.Tokens = tokens;
        config.ModelConfig.NumThreads = Math.Max(1, options.NumThreads);
        config.ModelConfig.Debug = 0;

        bool useHotwords = options.Hotwords.Count > 0;
        if (useHotwords)
        {
            // 引擎硬限制：只有改进束搜索支持热词，贪心搜索会完全忽略热词。
            config.DecodingMethod = "modified_beam_search";

            // ★ 不要设置 ModelingUnit。实测两条自动转码路径都不可用：
            //   · "bpe"      要求词表是「词元 分数」两列，而 bpe.model 是 sentencepiece 二进制格式，
            //                 手工导出两列后引擎能加载，但热词完全不生效；
            //   · "cjkchar"  按裸单字切分，而词表里裸汉字有 0 条（4000 条汉字全带 ▁），直接报错。
            // 所以热词必须由 SpeechVocabulary 自行编码后写入文件。
            var vocabulary = SpeechVocabulary.Load(options.ModelDirectory);
            config.HotwordsFile = WriteHotwordsFile(options.Hotwords, vocabulary);
            config.HotwordsScore = options.HotwordsScore;
        }
        else
        {
            config.DecodingMethod = "greedy_search";
        }

        _recognizer = new SherpaOnnx.OfflineRecognizer(config);
        HotwordsEnabled = useHotwords;
    }

    /// <summary>
    /// 热词是否已启用。启用时解码方式为改进束搜索。
    /// </summary>
    public bool HotwordsEnabled { get; }

    /// <summary>
    /// 当前已累积的音频时长（秒）。
    /// </summary>
    public double BufferedSeconds
    {
        get { lock (_gate) return _buffer.Count / 16000.0; }
    }

    /// <summary>
    /// 追加一段解码后的音频。样本为 16 位有符号整数，采样率固定 16kHz 单声道。
    /// </summary>
    public void Append(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty) return;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            for (int i = 0; i < samples.Length; i++)
            {
                _buffer.Add(samples[i] / 32768.0f);
            }
        }
    }

    /// <summary>
    /// 清空已累积的音频，用于开始新一轮说话。
    /// </summary>
    public void Reset()
    {
        lock (_gate)
        {
            _buffer.Clear();
        }
    }

    /// <summary>
    /// 对已累积的音频做一次性识别，返回识别文字并清空缓冲。
    /// 音频为空或过短时返回空字符串。
    /// </summary>
    public string Recognize()
    {
        float[] samples;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // 少于 0.1 秒的音频几乎必然是误触，不送进模型。
            if (_buffer.Count < 1600) return string.Empty;

            samples = _buffer.ToArray();
            _buffer.Clear();
        }

        var recognizer = _recognizer;
        if (recognizer is null) return string.Empty;

        using var stream = recognizer.CreateStream();
        stream.AcceptWaveform(16000, samples);
        recognizer.Decode(stream);
        return NormalizeRecognizedText(stream.Result.Text);
    }

    /// <summary>
    /// 清理识别结果里的两类噪声，让上屏文字符合中文排版习惯。
    ///
    /// 一、中文标点后面的多余空格。模型输出的英文按空格分词，
    ///     中文标点却也常被带上一个空格（「是的， 我们」）。这种空格在
    ///     中文里完全没有意义，上屏后看着像打字没对齐。
    ///
    /// 二、句末的句号。语音输入的典型用法是「说一句话然后回车发出去」，
    ///     句号留在末尾是多余的噪声；而且句号会占掉一次自动回车的语义。
    ///     问号、叹号保留 —— 它们承载语气，删掉会改变意思。
    ///
    /// 只动标点，不碰任何实际文字内容；英文单词之间的空格一律保留。
    /// </summary>
    internal static string NormalizeRecognizedText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            // 前面刚写过一个中文标点时，紧跟的空格直接吃掉。
            if (c == ' ' && sb.Length > 0 && IsChinesePunctuation(sb[^1])) continue;
            sb.Append(c);
        }

        string text = sb.ToString().Trim();

        // 句末句号只删一次，且只删紧贴末尾的那一个。
        // 省略号（……）由两个「…」组成，不在此列 —— 它不是句号。
        if (text.EndsWith('。')) text = text[..^1];

        return text;
    }

    /// <summary>判断是否为中文全角标点。</summary>
    private static bool IsChinesePunctuation(char c) => c is
        '，' or '。' or '？' or '！' or '、' or '；' or '：' or
        '“' or '”' or '‘' or '’' or '（' or '）' or '《' or '》';

    /// <summary>
    /// 累积音频后立即识别，不清空缓冲之外的状态。用于调试与测试。
    /// </summary>
    public string RecognizeSamples(ReadOnlySpan<short> samples)
    {
        Append(samples);
        return Recognize();
    }

    /// <summary>
    /// 把热词按模型词表编码成引擎能识别的词元序列。
    ///
    /// 引擎的两条「自动转码」路径都不可用（详见 SpeechVocabulary 的说明），
    /// 所以必须自己切。切不出来的词直接丢弃——宁可少一个热词，
    /// 也不能把非法路径写进热词文件污染正常语句。
    /// </summary>
    internal static IReadOnlyList<string> EncodeHotwords(
        IEnumerable<string> hotwords,
        SpeechVocabulary vocabulary)
    {
        var encoded = new List<string>();

        foreach (string word in hotwords)
        {
            if (string.IsNullOrWhiteSpace(word)) continue;

            string? tokens = vocabulary.Encode(word.Trim());
            if (!string.IsNullOrEmpty(tokens))
            {
                encoded.Add(tokens);
            }
        }

        return encoded;
    }

    /// <summary>
    /// 从 tokens.txt 读取词表（只取词元列）。
    /// </summary>
    internal static SpeechVocabulary LoadVocabulary(string tokensPath) =>
        SpeechVocabulary.FromTokensFile(tokensPath);

    private static string WriteHotwordsFile(IReadOnlyList<string> hotwords, SpeechVocabulary vocabulary)
    {
        string path = Path.Combine(Path.GetTempPath(), "remote-buddy-hotwords.txt");
        File.WriteAllLines(path, EncodeHotwords(hotwords, vocabulary));
        return path;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _recognizer?.Dispose();
            _recognizer = null;
            _buffer.Clear();
        }
    }
}
