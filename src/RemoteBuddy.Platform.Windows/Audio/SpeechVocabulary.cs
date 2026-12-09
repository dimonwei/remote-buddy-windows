// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.Platform.Windows.Audio;

/// <summary>
/// 语音识别模型的词表与分词器。
///
/// 本模型用 sentencepiece unigram 训练（bpe.model 里 trainer_spec 标注
/// <c>data/lang_punc3/unigram_5000</c>），词表是**混合建模单元**：
///
/// - 中文：每个字都是独立词元，且一律带词首标记「▁」（如 <c>▁一</c>、<c>▁般</c>）。
///   词表里裸汉字有 0 条，所以汉字热词必须逐字加「▁」。
/// - 英文：既有整词词元（如 <c>▁the</c>、<c>▁yes</c>），也有子词词元
///   （如 <c>on</c>、<c>da</c>、<c>ent</c>、<c>ly</c>）。
///   一个英文词该切成几段，要按 unigram 分数求最优路径决定——
///   实测模型把 Monday 切成 <c>M on da y</c>、frequently 切成 <c>f re q u ent ly</c>，
///   既不是整词，也不是逐字母。
///
/// 只有词首那一段带「▁」，后续子词不带。所以热词编码不能简单地
/// 「逐字加前缀」或「整词优先」，必须做最优切分，否则热词路径与模型
/// 真实编码路径对不上，等于白配。
/// </summary>
internal sealed class SpeechVocabulary : IEnumerable<string>
{
    /// <summary>词首标记。sentencepiece 用它区分词首与词中。</summary>
    private const string WordStart = "▁";

    private readonly Dictionary<string, float> _pieces;

    private SpeechVocabulary(Dictionary<string, float> pieces) => _pieces = pieces;

    /// <summary>
    /// 加载模型目录下的词表。
    ///
    /// 优先用带分数的分词模型（bpe.model），切分路径与模型真实编码一致；
    /// 缺失时退回 tokens.txt 的无分数词表（贪心最长匹配），质量略差但不会产出非法路径。
    /// </summary>
    public static SpeechVocabulary Load(string modelDirectory) =>
        TryFromSentencePieceModel(Path.Combine(modelDirectory, "bpe.model"))
        ?? FromTokensFile(Path.Combine(modelDirectory, "tokens.txt"));

    /// <summary>
    /// 从 tokens.txt 读取词表（只取词元列，不含分数）。
    /// 缺失分数时退化为贪心最长匹配，切分质量略差但不会产出非法路径。
    /// </summary>
    public static SpeechVocabulary FromTokensFile(string tokensPath)
    {
        var pieces = new Dictionary<string, float>(StringComparer.Ordinal);

        foreach (string line in File.ReadAllLines(tokensPath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string token = line.Split(' ', 2)[0];
            // 没有分数时给 0，贪心最长匹配会优先取长词元。
            pieces.TryAdd(token, 0f);
        }

        return new SpeechVocabulary(pieces);
    }

    /// <summary>
    /// 从 sentencepiece 模型文件（bpe.model）读取词元与分数。
    /// 文件不存在或解析失败时返回 null，由调用方退回无分数模式。
    /// </summary>
    public static SpeechVocabulary? TryFromSentencePieceModel(string modelPath)
    {
        if (!File.Exists(modelPath)) return null;

        try
        {
            byte[] data = File.ReadAllBytes(modelPath);
            var pieces = ParseSentencePiece(data);
            return pieces.Count > 0 ? new SpeechVocabulary(pieces) : null;
        }
        catch (Exception ex)
        {
            Core.Diagnostics.AppLogger.Warn(
                $"分词模型解析失败，改用无分数词表：{ex.Message}", "SpeechVocabulary");
            return null;
        }
    }

    /// <summary>
    /// 解析 sentencepiece 模型，只取词元与分数。
    ///
    /// 该文件是 protobuf 编码的 ModelProto：字段 1 是重复的 SentencePiece 消息，
    /// 其中字段 1 为词元字符串、字段 2 为分数（float）。这里手写解析，
    /// 避免为几十行逻辑引入第三方依赖。
    /// </summary>
    private static Dictionary<string, float> ParseSentencePiece(byte[] data)
    {
        var pieces = new Dictionary<string, float>(StringComparer.Ordinal);
        int pos = 0;

        while (pos < data.Length)
        {
            (int field, int wireType, pos) = ReadTag(data, pos);

            if (field == 1 && wireType == 2)
            {
                (byte[] payload, pos) = ReadLengthDelimited(data, pos);
                var (piece, score) = ParseSentencePieceEntry(payload);
                if (piece is not null) pieces[piece] = score;
            }
            else
            {
                pos = SkipField(data, pos, wireType);
            }
        }

        return pieces;
    }

    private static (string? Piece, float Score) ParseSentencePieceEntry(byte[] data)
    {
        string? piece = null;
        float score = 0f;
        int pos = 0;

        while (pos < data.Length)
        {
            (int field, int wireType, pos) = ReadTag(data, pos);

            if (field == 1 && wireType == 2)
            {
                (byte[] payload, pos) = ReadLengthDelimited(data, pos);
                piece = System.Text.Encoding.UTF8.GetString(payload);
            }
            else if (field == 2 && wireType == 5)
            {
                score = BitConverter.ToSingle(data, pos);
                pos += 4;
            }
            else
            {
                pos = SkipField(data, pos, wireType);
            }
        }

        return (piece, score);
    }

    private static (int Field, int WireType, int Pos) ReadTag(byte[] data, int pos)
    {
        ulong tag = ReadVarint(data, ref pos);
        return ((int)(tag >> 3), (int)(tag & 0x7), pos);
    }

    private static (byte[] Payload, int Pos) ReadLengthDelimited(byte[] data, int pos)
    {
        int length = (int)ReadVarint(data, ref pos);
        var payload = new byte[length];
        Buffer.BlockCopy(data, pos, payload, 0, length);
        return (payload, pos + length);
    }

    private static ulong ReadVarint(byte[] data, ref int pos)
    {
        ulong result = 0;
        int shift = 0;

        while (true)
        {
            byte b = data[pos++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return result;
            shift += 7;
        }
    }

    private static int SkipField(byte[] data, int pos, int wireType)
    {
        switch (wireType)
        {
            case 0: ReadVarint(data, ref pos); return pos;          // varint
            case 1: return pos + 8;                                  // 64 位
            case 2:                                                   // 长度前缀：必须连内容一起跳过
                int length = (int)ReadVarint(data, ref pos);
                return pos + length;
            case 5: return pos + 4;                                  // 32 位
            default: throw new InvalidDataException($"未知的 protobuf 线类型：{wireType}");
        }
    }

    /// <summary>
    /// 把一个热词编码成引擎认得的词元串（空格分隔）。无法编码时返回 null。
    ///
    /// 做法：按 unigram 分数求最优切分路径（Viterbi），规则如下：
    ///
    /// 1. **汉字**词元自身就带「▁」（如 <c>▁一</c>），词表里裸汉字有 0 条，
    ///    所以汉字任何位置都必须带标记。
    /// 2. **拉丁与符号**词元一律**不带**标记。实测模型把 Monday 切成
    ///    <c>M on da y</c>、tomorrow 切成 <c>to m or ro w</c>，全程无标记；
    ///    而带标记的 <c>▁to m or ro w</c> 会让引擎把句中正常的 <c>today</c>
    ///    强行改成 <c>to day</c>——热词反而污染正常语句。
    /// 3. 禁止裸「▁」单独成段——词表里有这个词元，但模型从不输出它，
    ///    一旦放行就会产出 <c>▁ M on ▁day</c> 这种模型不认的路径。
    /// </summary>
    /// <summary>词表里的词元总数。</summary>
    public int Count => _pieces.Count;

    /// <summary>词表里是否含某个词元。</summary>
    public bool Contains(string token) => _pieces.ContainsKey(token);

    public string? Encode(string word)
    {
        if (string.IsNullOrEmpty(word)) return null;

        int length = word.Length;
        var best = new (float Score, List<string>? Path)?[length + 1];
        best[0] = (0f, []);

        for (int i = 0; i < length; i++)
        {
            if (best[i] is not { } from) continue;

            for (int j = i + 1; j <= length; j++)
            {
                string segment = word[i..j];

                foreach (string token in CandidateTokens(segment))
                {
                    if (!_pieces.TryGetValue(token, out float pieceScore)) continue;

                    float score = from.Score + pieceScore;
                    if (best[j] is { } existing && existing.Score >= score) continue;

                    var path = new List<string>(from.Path!) { token };
                    best[j] = (score, path);
                }
            }
        }

        if (best[length] is not { } final || final.Path is null) return null;
        return string.Join(" ", final.Path);
    }

    /// <summary>
    /// 候选词元写法。裸标记一律排除——模型从不输出它。
    ///
    /// 这里必须区分两类词元，不能一刀切：
    ///
    /// - **汉字词元**自身就带「▁」（如 <c>▁一</c>、<c>▁般</c>），词表里裸汉字有 0 条。
    ///   标记是词元的一部分，不是附加的词首信号，所以任何位置都允许。
    /// - **拉丁子词**的「▁」是真正的词首信号（如 <c>▁day</c> 表示词首的 day）。
    ///   放进词中位置不合语法——实测模型把 Monday 切成 <c>M on da y</c>，
    ///   而非分数更高的 <c>M on ▁day</c>（-24.1 对 -31.3）。
    ///
    /// 首段对拉丁词元同样**不带**标记：实测把 <c>▁to m or ro w</c> 作为热词时，
    /// 引擎会把句中正常的 <c>today</c> 强行改成 <c>to day</c>；
    /// 而 <c>to m or ro w</c> 与模型真实输出完全一致，不产生这种误伤。
    /// </summary>
    private IEnumerable<string> CandidateTokens(string segment)
    {
        if (segment == WordStart) yield break;          // 裸 ▁ 不是有效路径

        if (IsCjkSegment(segment))
        {
            // 汉字：标记是词元自身的一部分，任何位置都允许。
            yield return WordStart + segment;
            yield return segment;
        }
        else
        {
            // 拉丁与符号：只用不带标记的写法。
            yield return segment;
        }
    }

    /// <summary>
    /// 判断片段是否为中日韩文字。标点与拉丁字母不算。
    /// </summary>
    private static bool IsCjkSegment(string segment)
    {
        foreach (char c in segment)
        {
            if (c is >= '\u4E00' and <= '\u9FFF') return true;      // 汉字
            if (c is >= '\u3400' and <= '\u4DBF') return true;      // 扩展 A
            if (c is >= '\u3040' and <= '\u30FF') return true;      // 假名
        }
        return false;
    }

    // ── 枚举支持：便于测试与诊断直接遍历词元 ──
    public IEnumerator<string> GetEnumerator() => _pieces.Keys.GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
