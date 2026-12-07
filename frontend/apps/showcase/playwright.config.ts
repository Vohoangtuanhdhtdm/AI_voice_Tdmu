import { defineConfig } from "@playwright/test";

// Môi trường có Chromium cài sẵn ở chỗ khác (cloud) có thể trỏ thẳng tới file chạy.
const chromiumPath = process.env.PLAYWRIGHT_CHROMIUM_PATH;

export default defineConfig({
  testDir: "./e2e",
  timeout: 30_000,
  fullyParallel: false,
  workers: 1,
  reporter: [["list"]],
  use: {
    baseURL: "http://localhost:4174",
    trace: "retain-on-failure",
    ...(chromiumPath ? { launchOptions: { executablePath: chromiumPath } } : {}),
  },
  // Không cần backend: mọi request /api/public/** được giả trong từng test.
  // Cần có packages/widget/dist trước khi build (prebuild chép widget vào public/).
  webServer: {
    command: "pnpm build && pnpm exec vite preview --port 4174 --strictPort",
    url: "http://localhost:4174/",
    timeout: 180_000,
    reuseExistingServer: !process.env.CI,
  },
});
