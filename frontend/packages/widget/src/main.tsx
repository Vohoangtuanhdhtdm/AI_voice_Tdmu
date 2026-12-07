import { render } from "preact";
import css from "./widget.css?inline";
import { Widget } from "./Widget";

const ROOT_ID = "tdmu-advisor-root";

export function mount(apiBase: string, host?: HTMLElement): void {
  const parent = host ?? document.body;
  if (document.getElementById(ROOT_ID) || parent.querySelector(`#${ROOT_ID}`)) return;

  const root = document.createElement("div");
  root.id = ROOT_ID;
  root.dataset.api = apiBase;
  parent.appendChild(root);

  const shadow = root.attachShadow({ mode: "open" });
  const style = document.createElement("style");
  style.textContent = css;
  shadow.appendChild(style);
  render(<Widget apiBase={apiBase} />, shadow);
}

function resolveApiBase(script: HTMLOrSVGScriptElement | null): string | null {
  const fromCurrent = script instanceof HTMLScriptElement ? script.dataset.api : undefined;
  const raw =
    fromCurrent ??
    document.querySelector<HTMLScriptElement>('script[src*="advisor-widget"][data-api]')?.dataset.api;
  if (!raw) return null;
  return raw.replace(/\/+$/, "");
}

// Đọc document.currentScript ngay lúc script chạy (sau đó nó thành null).
export function autoMount(script: HTMLOrSVGScriptElement | null = document.currentScript): void {
  const apiBase = resolveApiBase(script);
  if (!apiBase) {
    console.error("advisor-widget: thiếu data-api");
    return;
  }
  if (document.body) {
    mount(apiBase);
  } else {
    document.addEventListener("DOMContentLoaded", () => mount(apiBase), { once: true });
  }
}

// Chỉ bản build (IIFE nạp bằng <script>) tự chạy. Dev (index.html) và test gọi mount/autoMount trực tiếp,
// vì module script không có document.currentScript.
if (import.meta.env.PROD) {
  autoMount();
}
