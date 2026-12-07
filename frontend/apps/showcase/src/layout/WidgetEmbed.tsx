import { useEffect } from "react";
import { config } from "../config";

const SRC = "/advisor-widget.js";

/** Chèn script widget đúng một lần; không gỡ khi unmount (widget tự gắn vào trang). */
export default function WidgetEmbed() {
  useEffect(() => {
    if (document.querySelector(`script[src="${SRC}"]`)) return;
    const s = document.createElement("script");
    s.src = SRC;
    s.defer = true;
    s.setAttribute("data-api", config.apiBase);
    document.body.appendChild(s);
  }, []);
  return null;
}
