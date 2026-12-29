// Small functions for both areas. Public pages load nothing else.
(() => {
  "use strict";

  const oneYear = 365 * 24 * 60 * 60;
  const oneHour = 60 * 60 * 1000;

  // The same as in App.razor, which sends the right mode with the next page. "auto" follows the system.
  const darkMedia = { auto: "(prefers-color-scheme: dark)", dark: "all", light: "not all" };

  function setTheme(theme) {
    document.getElementById("theme-dark").media = darkMedia[theme];
    document.documentElement.dataset.theme = theme;
    const secure = location.protocol === "https:" ? ";secure" : "";
    const maxAge = theme === "auto" ? 0 : oneYear;
    document.cookie = `theme=${theme};path=/;max-age=${maxAge};samesite=lax${secure}`;
  }

  document.addEventListener("click", event => {
    const themeButton = event.target.closest("[data-set-theme]");
    if (themeButton) {
      setTheme(themeButton.dataset.setTheme);
    }
    if (event.target.closest("[data-reload]")) {
      location.reload();
    }
    // Close open menus after a click outside of them, on one of their links or on a color mode.
    for (const menu of document.querySelectorAll("details.menu[open]")) {
      if (!menu.contains(event.target) || event.target.closest(".menu-content a, [data-set-theme]")) {
        menu.removeAttribute("open");
      }
    }
  });

  document.addEventListener("keydown", event => {
    if (event.key === "Escape") {
      document.querySelectorAll("details.menu[open]").forEach(menu => menu.removeAttribute("open"));
    }
  });

  // An open dashboard page only uses a WebSocket, which cannot renew the login cookie. This does it while the page is
  // being used, but not for a forgotten tab.
  if (document.body.dataset.dashboard) {
    let extendedAt = Date.now();
    const extend = async () => {
      if (Date.now() - extendedAt < oneHour) {
        return;
      }
      extendedAt = Date.now();
      try {
        const response = await fetch("/session/extend", { method: "POST" });
        if (response.status === 401) {
          location.reload();
        }
      } catch {
        // No connection. The next use tries again after an hour, and the session lasts for days.
      }
    };
    document.addEventListener("pointerdown", extend);
    document.addEventListener("keydown", extend);
  }
})();
