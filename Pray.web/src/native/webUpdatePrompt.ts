import type { WebUpdateApi, WebUpdateSnapshot } from "./webUpdateTypes";

// Deliberately outside React, routing, bootstrap and the calculation engine:
// an update must remain usable when any of those fail to start or render.
export function installWebUpdatePrompt(api: WebUpdateApi): void {
  const host = document.createElement("div");
  host.dataset.selectorName = "app:update-dialog";
  host.setAttribute("role", "dialog");
  host.setAttribute("aria-modal", "true");
  host.style.cssText = "position:fixed;inset:0;z-index:2147483647;background:#00171cbb;display:none;align-items:center;justify-content:center;padding:20px;font:18px system-ui,sans-serif;box-sizing:border-box";
  const panel = document.createElement("section");
  panel.style.cssText = "width:min(100%,440px);padding:24px;border-radius:20px;background:#082a30;color:#f1faf9;box-shadow:0 12px 60px #0008;text-align:center";
  const title = document.createElement("h2");
  title.id = "pray-update-title";
  title.style.cssText = "font-size:23px;margin:0 0 16px";
  host.setAttribute("aria-labelledby", title.id);
  const message = document.createElement("p");
  message.setAttribute("role", "status");
  const apply = document.createElement("button");
  apply.dataset.selectorName = "app:update-apply";
  apply.style.cssText = "display:block;width:100%;min-height:48px;border:0;border-radius:12px;background:#22b995;color:#001a1e;font:inherit;cursor:pointer;margin-top:20px";
  const later = document.createElement("button");
  later.style.cssText = "min-height:44px;background:transparent;color:inherit;border:0;font:inherit;cursor:pointer;margin-top:8px";
  panel.append(title, message, apply, later);
  host.append(panel);
  document.body.append(host);
  let dismissedVersion = "";
  let previousFocus: HTMLElement | null = null;
  let current: WebUpdateSnapshot;
  later.onclick = () => { dismissedVersion = current.availableVersion || current.latestVersion; render(current); };
  apply.onclick = () => {
    apply.disabled = true;
    void (current.status === "error" ? api.checkNow() : api.apply()).catch(() => {
      // The update API publishes its recoverable error state.
      render(api.getSnapshot());
    });
  };
  function render(value: WebUpdateSnapshot): void {
    current = value;
    const version = value.availableVersion || value.latestVersion;
    const visible = (value.status === "ready" || value.status === "applying" || (value.status === "error" && !!value.availableVersion))
      && (value.required || dismissedVersion !== version);
    const wasVisible = host.style.display !== "none";
    host.style.display = visible ? "flex" : "none";
    if (!visible) {
      if (wasVisible) previousFocus?.focus();
      return;
    }
    const ar = document.documentElement.lang.startsWith("ar");
    host.dir = ar ? "rtl" : "ltr";
    title.textContent = ar ? "تحديث التطبيق جاهز" : "App update ready";
    message.textContent = value.error ? (ar ? "تعذّر تطبيق التحديث. حاول مجددًا." : "Could not apply the update. Please retry.") : version;
    apply.textContent = value.status === "applying" ? (ar ? "جارٍ التحديث…" : "Updating…") : value.status === "error" ? (ar ? "إعادة المحاولة" : "Retry") : (ar ? "تحديث الآن" : "Update now");
    apply.disabled = value.status === "applying";
    later.textContent = ar ? "لاحقًا" : "Later";
    later.hidden = value.required || value.status === "applying";
    if (!wasVisible) {
      previousFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
      apply.focus();
    }
  }
  host.onkeydown = event => {
    if (event.key === "Tab") {
      event.preventDefault();
      (document.activeElement === apply && !later.hidden ? later : apply).focus();
    }
  };
  api.subscribe(render);
  new MutationObserver(() => render(current)).observe(document.documentElement, { attributes: true, attributeFilter: ["lang"] });
}
