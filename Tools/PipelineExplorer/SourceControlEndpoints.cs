using System.Net.Http.Headers;
using System.Text.Json;

// "Manage source control", as the dashboard does it: a GitHub personal access token lists the repos it
// reaches, the chosen repo becomes a Build Automation VCS connection (/api/vcs-connections), and workbenches
// are made from it the way the Pipeline Client API 1.0 documents:
//   POST …/workbenches { type: "git", repo, branch, vcsConnectionId, name }
// The token only goes to api.github.com (here) and Build Automation (the connection); it is never stored or logged.
static class SourceControlEndpoints
{
    static readonly HttpClient github = new() { BaseAddress = new Uri("https://api.github.com/"), Timeout = TimeSpan.FromSeconds(30) };

    public static void MapSourceControl(this WebApplication app, RouteGroupBuilder api)
    {
        // The token's user and the repos it can reach (newest first), for the Repository dropdown.
        api.MapPost("/github/repos", async (GitHubToken body, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.Token)) return Results.BadRequest(new { error = "a personal access token is required" });
            var token = body.Token.Trim();
            using var user = await Get(token, "user", ct);
            var login = user.RootElement.GetProperty("login").GetString();
            var repos = new List<object>();
            for (var page = 1; page <= 5; page++)
            {
                using var doc = await Get(token, $"user/repos?per_page=100&sort=updated&affiliation=owner,collaborator,organization_member&page={page}", ct);
                foreach (var r in doc.RootElement.EnumerateArray())
                    repos.Add(new
                    {
                        fullName = r.GetProperty("full_name").GetString(),
                        cloneUrl = r.GetProperty("clone_url").GetString(),
                        defaultBranch = r.TryGetProperty("default_branch", out var d) ? d.GetString() : null,
                        @private = r.TryGetProperty("private", out var p) && p.GetBoolean(),
                        canPush = r.TryGetProperty("permissions", out var perm) && perm.TryGetProperty("push", out var push) && push.GetBoolean(),
                    });
                if (doc.RootElement.GetArrayLength() < 100) break;
            }
            return Results.Ok(new { login, repos });
        });

        // A repo's branches (a workbench is created "on an existing branch").
        api.MapPost("/github/branches", async (GitHubBranches body, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.Token) || string.IsNullOrWhiteSpace(body.Repo))
                return Results.BadRequest(new { error = "token and repo are required" });
            if (!System.Text.RegularExpressions.Regex.IsMatch(body.Repo, @"^[A-Za-z0-9_.\-]+/[A-Za-z0-9_.\-]+$"))
                return Results.BadRequest(new { error = "repo is owner/name" });
            using var doc = await Get(body.Token.Trim(), $"repos/{body.Repo}/branches?per_page=100", ct);
            return Results.Ok(doc.RootElement.EnumerateArray().Select(b => b.GetProperty("name").GetString()).ToList());
        });
    }

    static async Task<JsonDocument> Get(string token, string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.UserAgent.ParseAdd("pipeline-explorer");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var res = await github.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            // GitHub's message only (never the request: it holds the token).
            string? msg = null;
            try { msg = JsonDocument.Parse(text).RootElement.GetProperty("message").GetString(); } catch { }
            throw new InvalidOperationException((int)res.StatusCode == 401
                ? "GitHub rejected the token (expired or revoked). Make a new one and try again."
                : $"GitHub answered HTTP {(int)res.StatusCode}: {msg ?? "no message"}");
        }
        return JsonDocument.Parse(text);
    }
}

record GitHubToken(string? Token);
record GitHubBranches(string? Token, string? Repo);
