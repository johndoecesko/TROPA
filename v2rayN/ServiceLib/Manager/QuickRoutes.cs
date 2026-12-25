namespace ServiceLib.Manager;

public static class QuickRoutes
{
    public static RulesItem Create(string input, bool application, int action)
    {
        var value = input.Trim();
        if (value.Length is 0 or > 253) throw new ArgumentException("Введите домен или имя программы");
        var rule = new RulesItem { Id = Guid.NewGuid().ToString("N"), OutboundTag = action switch
        {
            0 => Global.ProxyTag, 1 => Global.DirectTag, 2 => Global.BlockTag,
            _ => throw new ArgumentException("Выберите маршрут")
        }};
        if (application)
        {
            if (!Regex.IsMatch(value, @"^[\p{L}\d_. -]+$") || value is "." or "..")
                throw new ArgumentException("Укажите имя процесса без пути");
            value = Utils.GetExeName(value);
            rule.Process = [value];
        }
        else
        {
            value = new System.Globalization.IdnMapping { UseStd3AsciiRules = true }
                .GetAscii(value.TrimEnd('.')).ToLowerInvariant();
            if (!value.Contains('.') || Uri.CheckHostName(value) != UriHostNameType.Dns)
                throw new ArgumentException("Ожидается домен без протокола и пути");
            rule.Domain = ["domain:" + value];
        }
        rule.Remarks = value;
        return rule;
    }

    public static string Describe(RulesItem rule) =>
        $"{(rule.Process?.Count > 0 ? "Программа" : "Сайт")} · {rule.Remarks} → " +
        (rule.OutboundTag switch { Global.ProxyTag => "VPN", Global.DirectTag => "напрямую", _ => "блокировка" });

    public static RulesItem? Match(IEnumerable<RulesItem> rules, RulesItem query) =>
        rules.FirstOrDefault(r => r.Enabled && (query.Process != null
            ? r.Process?.Contains(query.Remarks, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal) == true
            : r.Domain?.Count > 0 && (query.Remarks == r.Remarks ||
                query.Remarks.EndsWith("." + r.Remarks, StringComparison.OrdinalIgnoreCase))));

    public static RoutingItem? Merge(RoutingItem? original, List<RulesItem>? custom, bool tun)
    {
        if (custom == null || custom.Count == 0) return original;
        var active = custom.Where(r => r.Enabled && (r.Process == null || tun)).ToList();
        if (active.Count == 0) return original;
        // Never mutate database presets or the user's subscription on a rebuild.
        var result = original == null ? new RoutingItem() : JsonUtils.DeepCopy(original);
        if (!string.IsNullOrWhiteSpace(result.RuleSet))
            active.AddRange(JsonUtils.Deserialize<List<RulesItem>>(result.RuleSet) ?? throw new InvalidDataException("Правила"));
        result.RuleSet = JsonUtils.Serialize(active);
        result.RuleNum = active.Count;
        return result;
    }
}
