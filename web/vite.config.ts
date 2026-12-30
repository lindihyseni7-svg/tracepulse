import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";
import { defineConfig } from "vite";

export default defineConfig({
  plugins: [react(), tailwindcss()],
  // Built into the folder that the API serves. Nothing is put into the page as data, because the security policy forbids it.
  build: { outDir: "../src/TracePulse.Api/wwwroot", emptyOutDir: true, assetsInlineLimit: 0 },
  server: { proxy: { "/api": "http://localhost:5080", "/openapi": "http://localhost:5080" } },
});
