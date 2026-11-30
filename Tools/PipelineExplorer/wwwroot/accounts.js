// Unity account: which of the Unity CLI's stored accounts the Explorer signs in with, signing in to another one
// (opens the browser), and the active account's organizations. Switching account changes which orgs and
// projects the Explorer can reach, so the dialog ends by picking an org.
const Accounts = (() => {
  let busy = false;

  const initials = (s) => (s ?? "?").split(/[\s@._-]+/).filter(Boolean).slice(0, 2).map((w) => w[0].toUpperCase()).join("") || "?";
  // A stable hue per name, so each account/org keeps its colour.
  const hue = (s) => [...(s ?? "")].reduce((a, c) => (a * 31 + c.charCodeAt(0)) % 9973, 7) * 137 % 360;
  const avatar = (text, seed, cls = "") => h("span", { class: `acct-avatar ${cls}`, style: `--h:${hue(seed)}`, "aria-hidden": "true" }, initials(text));

  async function open() {
    const err = h("div", { class: "callout bad dialog-error", hidden: true });
    const showError = (text) => { err.hidden = !text; put(err, h("span", { class: "dot bad" }), h("div", {}, h("p", {}, text ?? ""))); };
    const status = h("div", { class: "acct-status", hidden: true });
    const list = h("ul", { class: "acct-list" }, h("li", { class: "acct-empty" }, "Loading accounts…"));
    const login = h("button", { class: "acct-add", type: "button" },
      h("span", { class: "acct-avatar add", "aria-hidden": "true" }, h("i", { class: "ph ph-plus" })),
      h("span", {}, h("b", {}, "Add another account"), h("small", {}, "Opens Unity sign-in in your browser")));
    const search = h("input", { type: "search", class: "acct-search", placeholder: "Search organizations", "aria-label": "Search organizations", spellcheck: "false" });
    const orgList = h("ul", { class: "org-list", role: "listbox", "aria-label": "Organizations" }, h("li", { class: "acct-empty" }, "Loading organizations…"));
    const useOrg = h("button", { class: "btn primary" }, h("span", {}, "Open organization"), h("i", { class: "ph ph-arrow-right" }));
    useOrg.disabled = true;
    let orgs = [], chosen = null;

    const setBusy = (text) => {
      busy = !!text;
      status.hidden = !text;
      put(status, text ? [h("span", { class: "spin" }), h("span", {}, text)] : null);
      for (const b of overlay.querySelectorAll("button:not(.cancel)")) b.disabled = busy;
      if (!busy) useOrg.disabled = !chosen;
    };

    async function loadAccounts() {
      try {
        const accounts = await getJson("/api/accounts");
        put(list, accounts.length ? accounts.map((a) => {
          const meta = [a.primaryOrg ? `default org ${a.primaryOrg}` : null, a.signedIn ? null : "signed out"].filter(Boolean).join(" · ");
          return h("li", { class: "acct" + (a.active ? " current" : "") + (a.signedIn ? "" : " signed-out") },
            avatar(a.email, a.email),
            h("div", { class: "acct-text" }, h("b", {}, a.email ?? "(no email)"), h("small", {}, meta || (a.name ?? ""))),
            a.active ? h("span", { class: "acct-badge" }, h("i", { class: "ph ph-check" }), "Active")
              : h("button", { class: "btn small", type: "button", onclick: () => switchTo(a) }, a.signedIn ? "Switch" : "Sign in"));
        }) : h("li", { class: "acct-empty" }, "No accounts yet. Add one below."));
        label(accounts);
      } catch (e) { put(list, h("li", { class: "acct-empty" }, describeError(e))); }
    }

    function renderOrgs() {
      const q = search.value.trim().toLowerCase();
      const current = $("org").value.trim();
      const shown = orgs.filter((o) => !q || `${o.name} ${o.id}`.toLowerCase().includes(q));
      put(orgList, shown.length ? shown.map((o) => h("li", {
        class: "org" + (o.id === chosen ? " chosen" : ""), role: "option", tabindex: "0", "aria-selected": String(o.id === chosen), "data-id": o.id,
        onclick: () => choose(o.id), ondblclick: () => { choose(o.id); useOrg.click(); },
        onkeydown: (e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); choose(o.id); } },
      },
        avatar(o.name, o.id, "square"),
        h("div", { class: "acct-text" }, h("b", {}, o.name ?? o.id), h("small", { class: "mono" }, o.id)),
        h("span", { class: "org-tags" },
          o.id === current ? h("span", { class: "chip accent" }, "current") : null,
          o.role ? h("span", { class: "chip" }, o.role) : null),
        h("i", { class: "ph ph-check org-check", "aria-hidden": "true" })))
        : h("li", { class: "acct-empty" }, orgs.length ? "No organization matches." : "This account has no organizations."));
    }

    function choose(id) {
      chosen = id;
      for (const li of orgList.children) {
        const on = li.dataset.id === id;
        li.classList.toggle("chosen", on);
        li.setAttribute("aria-selected", String(on));
      }
      useOrg.disabled = busy || !chosen;
    }

    async function loadOrgs() {
      chosen = null; useOrg.disabled = true;
      put(orgList, h("li", { class: "acct-empty" }, "Loading organizations…"));
      try {
        orgs = await getJson("/api/accounts/orgs");
        const current = $("org").value.trim();
        if (orgs.some((o) => o.id === current)) chosen = current;
        renderOrgs();
      } catch (e) { orgs = []; put(orgList, h("li", { class: "acct-empty" }, "Couldn't list organizations.")); showError(describeError(e)); }
      useOrg.disabled = busy || !chosen;
    }

    async function switchTo(a) {
      showError(null);
      setBusy(`Switching to ${a.email}…`);
      try {
        await postJson("/api/accounts/switch", { account: a.email });
      } catch (e) {
        if (e.body?.needsLogin) { setBusy(null); return signIn(`${a.email} is signed out.`); }
        setBusy(null); showError(describeError(e)); return;
      }
      setBusy(null);
      await afterChange();
    }

    async function signIn(why) {
      showError(null);
      setBusy(`${why ? `${why} ` : ""}Finish signing in in your browser (up to 5 minutes)…`);
      try { await postJson("/api/accounts/login"); }
      catch (e) { setBusy(null); showError(describeError(e)); return; }
      setBusy(null);
      await afterChange();
    }

    // A new account: forget the workbench, refresh the token pill, and pick an org it can reach.
    async function afterChange() {
      App.wb = null;
      await loadConfig().catch(() => {});
      search.value = "";
      await Promise.all([loadAccounts(), loadOrgs()]);
      search.focus();
    }

    login.onclick = () => signIn();
    search.oninput = renderOrgs;
    useOrg.onclick = async () => {
      const org = chosen;
      if (!org) return;
      done();
      $("org").value = org;
      await loadOrg(org, null);
      banner("Pick a project in the Project list.", "info");
      $("projectSel").focus();
    };

    const done = () => { if (!busy) overlay.remove(); };
    const overlay = h("div", { class: "overlay", onclick: (e) => e.target === overlay && done() },
      h("div", { class: "dialog acct-dialog", role: "dialog", "aria-modal": "true", "aria-label": "Unity account" },
        h("header", { class: "acct-head" },
          h("span", { class: "acct-icon", "aria-hidden": "true" }, h("i", { class: "ph ph-user-circle" })),
          h("div", {}, h("h3", {}, "Unity account"), h("p", {}, "The Explorer uses the Unity CLI's active account. Each account sees its own organizations.")),
          h("button", { class: "btn ghost cancel acct-close", type: "button", "aria-label": "Close", onclick: done }, h("i", { class: "ph ph-x" }))),
        err, status,
        h("section", { class: "acct-section" }, h("h4", {}, "Accounts"), list, login),
        h("section", { class: "acct-section" }, h("h4", {}, "Organization"), search, orgList),
        h("footer", { class: "acct-foot" },
          h("small", { class: "muted" }, "Double-click an organization to open it."),
          h("div", { class: "row-end" }, h("button", { class: "btn cancel", onclick: done }, "Cancel"), useOrg))));
    overlay.addEventListener("keydown", (e) => { if (e.key === "Escape") done(); });
    document.body.append(overlay);
    await Promise.all([loadAccounts(), loadOrgs()]);
    orgList.querySelector(".chosen")?.scrollIntoView({ block: "nearest" });
  }

  // The header button shows the active account.
  function label(accounts) {
    const b = $("changeToken");
    const active = accounts?.find((a) => a.active);
    if (!b) return;
    b.textContent = active?.email ?? "Sign in";
    b.title = active ? `Unity account (Unity CLI): ${active.email}. Click to switch account or organization.` : "Sign in with the Unity CLI";
  }

  async function refreshLabel() { try { label(await getJson("/api/accounts")); } catch { /* keep "Sign in" */ } }

  document.addEventListener("DOMContentLoaded", refreshLabel);
  return { open, refreshLabel };
})();
