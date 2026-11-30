using System.Diagnostics;
using System.Text.Json;

// Unity accounts, as the Unity CLI keeps them (`unity auth accounts | switch | login`). The Explorer signs in
// with whichever account is active, so switching account here switches which orgs and projects it can reach.
// No token ever passes through the page: the CLI holds them, and the server exchanges the active one.
static class AccountEndpoints
{
    public static void MapAccounts(this WebApplication app, RouteGroupBuilder api)
    {
        api.MapGet("/accounts", async (CancellationToken ct) =>
            await UnityCli.AccountsAsync(ct) is { } accounts ? Results.Ok(accounts) : Results.Problem("`unity auth accounts` failed"));

        // Make a stored account the active one, then sign the Explorer in with it.
        api.MapPost("/accounts/switch", async (Pipelines p, AccountChoice body, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.Account)) return Results.BadRequest(new { error = "account is required" });
            var r = await UnityCli.RunAsync(["auth", "switch", body.Account.Trim()], TimeSpan.FromSeconds(30), ct);
            if (r.Exit != 0) return Results.BadRequest(new { error = $"`unity auth switch` failed: {r.Problem}" });
            // A stored account that's signed out can't give a token: the page then offers to sign it in.
            if (await p.UseCliLoginAsync(ct) is { } problem)
                return Results.Conflict(new { error = $"That account is signed out. Sign in to it again. ({problem})", needsLogin = true });
            return Results.Ok(new { config = p.Describe(), accounts = await UnityCli.AccountsAsync(ct) });
        });

        // `unity auth login`: opens the browser to sign in (a new account, or a signed-out one), and waits for it.
        api.MapPost("/accounts/login", async (Pipelines p, CancellationToken ct) =>
        {
            var r = await UnityCli.RunAsync(["auth", "login"], TimeSpan.FromMinutes(5), ct);
            if (r.Exit != 0) return Results.BadRequest(new { error = r.TimedOut ? "Sign-in timed out (5 minutes). Try again." : $"`unity auth login` failed: {r.Problem}" });
            if (await p.UseCliLoginAsync(ct) is { } problem) return Results.BadRequest(new { error = problem });
            return Results.Ok(new { config = p.Describe(), accounts = await UnityCli.AccountsAsync(ct) });
        });

        // The active account's organizations, for the org picker.
        api.MapGet("/accounts/orgs", async (CancellationToken ct) =>
        {
            var r = await UnityCli.RunAsync(["cloud", "org", "--format", "json"], TimeSpan.FromSeconds(60), ct);
            if (r.Exit != 0) return Results.Problem($"`unity cloud org` failed: {r.Problem}");
            using var doc = JsonDocument.Parse(r.Out);
            var items = !doc.RootElement.TryGetProperty("data", out var d) ? default
                : d.ValueKind == JsonValueKind.Array ? d
                : d.TryGetProperty("organizations", out var orgs) ? orgs
                : d.TryGetProperty("items", out var i) ? i : default;
            if (items.ValueKind != JsonValueKind.Array) return Results.Ok(Array.Empty<object>());
            return Results.Ok(items.EnumerateArray().Select(o => new
            {
                id = Str(o, "genesisId") ?? Str(o, "id"),
                name = Str(o, "name"),
                role = Str(o, "role"),
            }).Where(o => o.id is not null).OrderBy(o => o.name, StringComparer.OrdinalIgnoreCase).ToList());
        });
    }

    static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString() : null;
}

record AccountChoice(string? Account);

static class UnityCli
{
    public record Result(int Exit, string Out, string Err, bool TimedOut)
    {
        // The CLI's own words, last line first (it prints a banner and hints around them).
        public string Problem => (Err.Trim().Length > 0 ? Err : Out).Trim().Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? $"exit {Exit}";
    }

    public static string Path =>
        Environment.GetEnvironmentVariable("UNITY_CLI") is { Length: > 0 } u ? u
        : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".unity", "bin", "unity") is var home && File.Exists(home) ? home
        : "unity";

    public static async Task<Result> RunAsync(IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Path) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("--no-banner");
        psi.Environment["UNITY_NO_PAGER"] = "1";
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("the Unity CLI didn't start");
        proc.StandardInput.Close(); // never wait on a prompt
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        var output = proc.StandardOutput.ReadToEndAsync(limit.Token);
        var error = proc.StandardError.ReadToEndAsync(limit.Token);
        try { await proc.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { proc.Kill(true); } catch { }
            return new Result(-1, "", "", true);
        }
        return new Result(proc.ExitCode, await output, await error, false);
    }

    // The stored accounts (no tokens: the CLI doesn't list them).
    public static async Task<List<object>?> AccountsAsync(CancellationToken ct)
    {
        var r = await RunAsync(["auth", "accounts", "--format", "json"], TimeSpan.FromSeconds(30), ct);
        if (r.Exit != 0) return null;
        using var doc = JsonDocument.Parse(r.Out);
        if (!doc.RootElement.TryGetProperty("data", out var d) || !d.TryGetProperty("accounts", out var list)) return [];
        return list.EnumerateArray().Select(a => (object)new
        {
            email = a.TryGetProperty("email", out var e) ? e.GetString() : null,
            name = a.TryGetProperty("name", out var n) ? n.GetString() : null,
            primaryOrg = a.TryGetProperty("primaryOrg", out var o) ? o.GetString() : null,
            active = a.TryGetProperty("isActive", out var act) && act.GetBoolean(),
            signedIn = a.TryGetProperty("signedIn", out var s) && s.GetBoolean(),
        }).ToList();
    }
}
