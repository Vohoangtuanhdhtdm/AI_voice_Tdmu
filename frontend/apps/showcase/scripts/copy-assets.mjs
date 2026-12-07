// Chép widget đã build và kết quả đánh giá vào public/ (không commit các file này).
import { copyFileSync, existsSync, mkdirSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const pub = join(root, "public");
mkdirSync(pub, { recursive: true });

const widget = join(root, "../../packages/widget/dist/advisor-widget.js");
if (existsSync(widget)) {
  copyFileSync(widget, join(pub, "advisor-widget.js"));
} else {
  console.warn("[copy-assets] Chưa có packages/widget/dist/advisor-widget.js, bỏ qua widget.");
}

const outDir = join(pub, "results");
rmSync(outDir, { recursive: true, force: true });
mkdirSync(outDir, { recursive: true });
const src = join(root, "../../../eval/results");
const names = existsSync(src) ? readdirSync(src).filter((f) => f.endsWith(".json") && f !== "index.json").sort() : [];
for (const f of names) copyFileSync(join(src, f), join(outDir, f));
writeFileSync(join(outDir, "index.json"), JSON.stringify(names));
