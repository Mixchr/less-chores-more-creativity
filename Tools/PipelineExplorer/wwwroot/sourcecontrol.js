// "Manage source control", like the dashboard: provider GitHub, a personal access token, the repository it
// reaches, Save. Save makes a Build Automation VCS connection for the repo; new workbenches then use it, as the
// Pipeline Client API 1.0 documents: POST …/workbenches { type: "git", repo, branch, vcsConnectionId }.
// The token goes to GitHub (listing repos) and Build Automation (the connection), and is never kept here.
(() => {
  const norm = (u) => (u ?? "").toLowerCase().replace(/\.git$/, "").replace(/\/+$/, "");

  async function open() {
    let connections = null, listError = null;
    try { connections = await getJson("/api/vcs-connections"); } catch (e) { listError = describeError(e); }
    const current = readPref("sourceControl.repo") ?? App.repository;
    const connected = connections?.find((c) => norm(c.url) === norm(current));

    const token = h("input", { type: "password", autocomplete: "off", spellcheck: "false", placeholder: "github_pat_…", "aria-label": "GitHub Personal Access Token" });
    const tokenState = h("small", { class: "muted" }, "Fine-grained, with Contents: read and write on the repo. Sent to GitHub and Build Automation, not kept here.");
    const check = h("button", { class: "btn small", type: "button" }, connected ? "Reauthorize" : "Check token");
    const repo = h("select", { "aria-label": "Repository", disabled: true }, h("option", { value: "" }, "Check the token to list repositories"));
    const err = h("div", { class: "callout bad dialog-error", hidden: true });
    const save = h("button", { class: "btn primary", disabled: true }, "Save");
    let login = null, repos = [];

    const showError = (text) => { err.hidden = !text; put(err, h("span", { class: "dot bad" }), h("div", {}, h("p", {}, text ?? ""))); };
    check.onclick = async () => {
      showError(null);
      if (!token.value.trim()) { showError("Paste a GitHub personal access token first."); return; }
      check.disabled = true; check.textContent = "Checking…";
      try {
        const r = await postJson("/api/github/repos", { token: token.value.trim() });
        login = r.login; repos = r.repos;
        put(tokenState, h("span", { class: "dot ok" }), ` Valid token for ${login} — ${repos.length} repositories.`);
        put(repo, repos.map((x) => h("option", { value: x.cloneUrl }, `${x.fullName}${x.private ? " 🔒" : ""}${x.canPush ? "" : " (read-only)"}`)));
        const match = repos.find((x) => norm(x.cloneUrl) === norm(current));
        if (match) repo.value = match.cloneUrl;
        repo.disabled = false; save.disabled = !repos.length;
      } catch (e) { showError(describeError(e)); }
      finally { check.disabled = false; check.textContent = connected ? "Reauthorize" : "Check token"; }
    };

    const rows = (connections ?? []).map((c) => {
      const state = h("span", { class: "muted small" });
      const validate = h("button", { class: "btn small ghost", type: "button", onclick: async () => {
        state.textContent = "checking…";
        try { const v = await postJson(`/api/vcs-connections/${enc(c.id)}/validate`); put(state, h("span", { class: `dot ${v.ok ? "ok" : "bad"}` }), v.ok ? " valid" : ` ${v.problem}`); }
        catch (e) { state.textContent = describeError(e); }
      } }, "Validate");
      const use = h("button", { class: "btn small ghost", type: "button", onclick: () => { pick(c.url, c.id); done(); } }, "Use");
      return h("li", { class: "sc-conn" + (c === connected ? " current" : "") },
        h("div", {}, h("b", {}, c.name), " ", h("span", { class: "muted small mono" }, `${c.gitProvider ?? c.type} · ${c.url}`)), state, validate, use);
    });

    save.onclick = async () => {
      showError(null);
      const chosen = repos.find((x) => x.cloneUrl === repo.value);
      if (!chosen) return;
      save.disabled = true; save.textContent = "Saving…";
      try {
        // An existing connection for the repo is replaced, so a new token (Reauthorize) takes effect.
        const old = connections?.find((c) => norm(c.url) === norm(chosen.cloneUrl));
        const made = await postJson("/api/vcs-connections", { name: chosen.fullName.split("/")[1], url: chosen.cloneUrl, user: login, token: token.value.trim() });
        if (old && old.id !== made.id) { try { await call("DELETE", `/api/vcs-connections/${enc(old.id)}`); } catch { /* keep both */ } }
        pick(chosen.cloneUrl, made.id);
        done();
      } catch (e) { showError(describeError(e)); save.disabled = false; save.textContent = "Save"; }
    };

    const done = () => overlay.remove();
    const overlay = h("div", { class: "overlay", onclick: (e) => e.target === overlay && done() },
      h("div", { class: "dialog sc", role: "dialog", "aria-modal": "true", "aria-label": "Manage source control" },
        h("h3", {}, "Manage source control"),
        h("p", {}, "Connect a GitHub repository. Pipeline creates workbenches from it through this VCS connection, and publishes back with it."),
        err,
        h("label", { class: "dialog-field" }, h("span", {}, "Provider"), h("select", { disabled: true }, h("option", {}, "GitHub"))),
        h("label", { class: "dialog-field" }, h("span", {}, "GitHub Personal Access Token"), h("div", { class: "sc-token" }, token, check), tokenState),
        h("label", { class: "dialog-field" }, h("span", {}, "Repository"), repo),
        connections?.length ? h("div", { class: "dialog-field" }, h("span", {}, "This project's connections"), h("ul", { class: "sc-conns" }, rows))
          : h("small", { class: "muted" }, listError ? `Couldn't list this project's connections: ${listError}` : "This project has no VCS connection yet."),
        h("div", { class: "row-end" }, h("button", { class: "btn", onclick: done }, "Cancel"), save)));
    overlay.addEventListener("keydown", (e) => { if (e.key === "Escape") done(); });
    document.body.append(overlay);
    token.focus();
  }

  // The repo the branch list and new workbenches use, and the connection they're made with.
  function pick(url, connectionId) {
    writePref("sourceControl.repo", url);
    writePref("vcsConnectionId", connectionId);
    App.repository = url;
    label();
    loadBranches().catch((e) => banner(describeError(e)));
  }

  function label() {
    const url = readPref("sourceControl.repo") ?? App.repository;
    const b = document.getElementById("sourceControl");
    if (b) b.querySelector("span").textContent = url ? url.replace(/^https:\/\/github\.com\//, "").replace(/\.git$/, "") : "Source control…";
  }

  document.addEventListener("DOMContentLoaded", () => {
    document.getElementById("sourceControl")?.addEventListener("click", open);
    label();
  });
})();
