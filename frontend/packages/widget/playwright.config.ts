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
    baseURL: "http://localhost:5174",
    trace: "retain-on-failure",
    launchOptions: {
      ...(chromiumPath ? { executablePath: chromiumPath } : {}),
      // Micro giả: tự cấp quyền và phát âm thanh thử thay cho thiết bị thật.
      args: ["--use-fake-ui-for-media-stream", "--use-fake-device-for-media-stream"],
    },
  },
  // Không cần backend: API và /ws/live được giả trong từng test.
  webServer: {
    command: "pnpm build && pnpm exec vite preview --port 5174 --strictPort",
    url: "http://localhost:5174/demo.html",
    timeout: 120_000,
    reuseExistingServer: !process.env.CI,
  },
});
