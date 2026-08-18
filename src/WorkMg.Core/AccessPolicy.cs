using System.Collections.Immutable;

namespace WorkMg.Core;

/// <summary>閲覧する利用者と、その利用者が持つ役割。</summary>
public sealed record Viewer
{
    public required string UserId { get; init; }
    public required ImmutableArray<string> Roles { get; init; }

    public static Viewer Of(string userId, params string[] roles)
        => new() { UserId = userId, Roles = [.. roles] };

    /// <summary>すべての項目を見られる利用者（管理用）。</summary>
    public static Viewer Administrator(string userId = "admin") => Of(userId, AccessPolicy.AdministratorRole);
}

/// <summary>
/// どの役割にどの項目まで見せるかの設定。
/// 明示的に許可していない項目は見せない（既定は非公開）。
/// 状態を読み取るだけで、状態を変えることはない。
/// </summary>
public sealed class AccessPolicy
{
    /// <summary>すべての項目を見られる特別な役割。</summary>
    public const string AdministratorRole = "管理者";

    /// <summary>その区分のすべての項目を表す指定。</summary>
    public const string AllFields = "*";

    private readonly ImmutableDictionary<string, ImmutableSortedSet<string>> _grants;

    private AccessPolicy(ImmutableDictionary<string, ImmutableSortedSet<string>> grants) => _grants = grants;

    public static Builder Create() => new();

    /// <summary>その利用者がその項目を見られるか。</summary>
    public bool CanSee(Viewer viewer, string area, string field)
    {
        foreach (var role in viewer.Roles)
        {
            if (string.Equals(role, AdministratorRole, StringComparison.Ordinal))
            {
                return true;
            }

            if (!_grants.TryGetValue(Key(role, area), out var fields))
            {
                continue;
            }

            if (fields.Contains(AllFields) || fields.Contains(field))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>その利用者がその区分を 1 項目でも見られるか。</summary>
    public bool CanSeeArea(Viewer viewer, string area)
    {
        foreach (var role in viewer.Roles)
        {
            if (string.Equals(role, AdministratorRole, StringComparison.Ordinal))
            {
                return true;
            }

            if (_grants.ContainsKey(Key(role, area)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 表から、その利用者に見せてよい項目だけを残す。
    /// 画面表示もファイル書き出しも、必ずこの関数を通す。
    /// </summary>
    public ReportTable Apply(Viewer viewer, ReportTable table)
    {
        if (!CanSeeArea(viewer, table.Area))
        {
            return ReportTable.Empty(table.Area) with { TotalCount = 0 };
        }

        var visible = table.Columns.Where(c => CanSee(viewer, table.Area, c)).ToImmutableArray();
        if (visible.Length == table.Columns.Length)
        {
            return table;
        }

        var rows = table.Rows
            .Select(row => ReportRow.From(
                row.Values.Where(kv => visible.Contains(kv.Key))))
            .ToImmutableArray();

        return table with { Columns = visible, Rows = rows };
    }

    /// <summary>設定されている役割の一覧。</summary>
    public ImmutableSortedSet<string> Roles
        => _grants.Keys.Select(k => k[..k.IndexOf('|')]).ToImmutableSortedSet(StringComparer.Ordinal);

    private static string Key(string role, string area) => $"{role}|{area}";

    /// <summary>公開設定の組み立て役。</summary>
    public sealed class Builder
    {
        private readonly Dictionary<string, ImmutableSortedSet<string>> _grants = [];

        /// <summary>ある役割に、ある区分の指定項目を見せる。</summary>
        public Builder Allow(string role, string area, params string[] fields)
        {
            var key = Key(role, area);
            var current = _grants.TryGetValue(key, out var existing)
                ? existing
                : ImmutableSortedSet.Create<string>(StringComparer.Ordinal);
            _grants[key] = current.Union(fields);
            return this;
        }

        /// <summary>ある役割に、ある区分のすべての項目を見せる。</summary>
        public Builder AllowAll(string role, string area) => Allow(role, area, AllFields);

        public AccessPolicy Build() => new(_grants.ToImmutableDictionary(StringComparer.Ordinal));
    }
}
