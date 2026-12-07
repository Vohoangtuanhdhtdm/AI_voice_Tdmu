// Kiểm tra kích thước bản build: dist/advisor-widget.js (kích thước thô, chưa gzip) không quá 120 KB.
import { statSync } from "node:fs";
import { fileURLToPath } from "node:url";

const LIMIT_BYTES = 120 * 1024;
const file = fileURLToPath(new URL("../dist/advisor-widget.js", import.meta.url));

let size;
try {
  size = statSync(file).size;
} catch {
  console.error(`check-size: không tìm thấy ${file}. Chạy "pnpm build" trước.`);
  process.exit(1);
}

const kb = (n) => (n / 1024).toFixed(1);
if (size > LIMIT_BYTES) {
  console.error(`check-size: advisor-widget.js ${kb(size)} KB vượt giới hạn ${kb(LIMIT_BYTES)} KB (thô).`);
  process.exit(1);
}
console.log(`check-size: advisor-widget.js ${kb(size)} KB / ${kb(LIMIT_BYTES)} KB (thô) — OK`);
