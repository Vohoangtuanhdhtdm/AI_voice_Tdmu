/// <reference types="vitest/config" />
import { defineConfig } from "vite";
import preact from "@preact/preset-vite";

export default defineConfig({
  plugins: [preact()],
  build: {
    lib: {
      entry: "src/main.tsx",
      formats: ["iife"],
      name: "TdmuAdvisorWidget",
      fileName: () => "advisor-widget.js",
    },
    copyPublicDir: true,
  },
  test: {
    environment: "jsdom",
    setupFiles: ["./vitest.setup.ts"],
    // Xử lý CSS thật để widget.css?inline có nội dung trong test.
    css: true,
    exclude: ["e2e/**", "**/node_modules/**", "**/dist/**"],
  },
});
