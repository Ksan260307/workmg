using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WorkMg.Core;

/// <summary>
/// 状態の指紋（内容から決まる短い文字列）を作る。
/// 同じ内容なら必ず同じ指紋になり、1 項目でも違えば別の指紋になる。
/// 組み立て直した結果が元と同じかを確かめるのに使う。
/// </summary>
public static class StateFingerprint
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
    };

    public static string Of<T>(T value)
    {
        var json = JsonSerializer.Serialize(value, Options);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>比較用に、状態をそのまま文字列にする（違いを目で見たいとき用）。</summary>
    public static string Describe<T>(T value)
        => JsonSerializer.Serialize(value, new JsonSerializerOptions(Options) { WriteIndented = true });
}
