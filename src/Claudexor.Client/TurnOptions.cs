using System.Globalization;

namespace Claudexor.Client;

/// <summary>Wire mapping from upstream ThreadTurnRequest and PaidBudget.</summary>
public static class TurnOptions
{
    public static Dictionary<string, object> Build(string prompt, string mode, string? harness, string access, IReadOnlyDictionary<string, string> options)
    {
        var result = new Dictionary<string, object> { ["prompt"] = prompt, ["mode"] = mode, ["access"] = access };
        if (harness is not null) result["primaryHarness"] = harness;
        result["web"] = options.GetValueOrDefault("web", "Auto").ToLowerInvariant();
        if (options.GetValueOrDefault("auth", "Thread default") is { } auth && auth != "Thread default")
            result["authPreference"] = auth == "API key" ? "api_key" : auth.ToLowerInvariant();
        if (options.GetValueOrDefault("budget") is { Length: > 0 } budget)
        {
            if (!double.TryParse(budget, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || !double.IsFinite(amount) || amount < 0)
                throw new GatewayException("Enter a non-negative budget in dollars, using a decimal point.");
            result["paidBudget"] = new { kind = "finite", maxUsd = amount };
        }
        if (options.GetValueOrDefault("pool:Auto", "True") != "True")
        {
            var pool = new[] { "Codex", "Claude", "Cursor", "OpenCode" }.Where(h => options.GetValueOrDefault("pool:" + h, "True") == "True").Select(h => h.ToLowerInvariant()).ToArray();
            if (pool.Length == 0) throw new GatewayException("Choose at least one harness or use Auto.");
            result["harnesses"] = pool;
        }
        if (mode == "agent")
        {
            result["review"] = options.GetValueOrDefault("Review changes") == "True";
            result["browser"] = options.GetValueOrDefault("Browser") == "True";
            result["delegate"] = options.GetValueOrDefault("Delegate") == "True";
            switch (options.GetValueOrDefault("strategy", "Single"))
            {
                case "Best-of": result["n"] = 2; break;
                case "Until-clean": result["untilClean"] = true; break;
                case "Create": result["create"] = true; break;
            }
        }
        return result;
    }
}
