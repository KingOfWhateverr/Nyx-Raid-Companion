import { resolve } from "node:path";
import { defineConfig } from "vite";

export default defineConfig({
  publicDir: false,
  server: {
    proxy: {
      "/questboard": {
        target: "https://127.0.0.1:6969",
        changeOrigin: true,
        secure: false,
      },
    },
  },
  esbuild: {
    jsx: "automatic",
    jsxImportSource: "preact",
  },
  build: {
    outDir: resolve(__dirname, "../NyxsQuestTracker.Server/Web/Ui/Dist"),
    emptyOutDir: true,
    cssCodeSplit: false,
    manifest: false,
    sourcemap: false,
    rollupOptions: {
      input: resolve(__dirname, "src/main.tsx"),
      output: {
        inlineDynamicImports: true,
        entryFileNames: "app.js",
        chunkFileNames: "app-[name].js",
        assetFileNames: (assetInfo) => {
          const name = assetInfo.names?.[0] ?? "";
          if (name.endsWith(".css")) {
            return "app.css";
          }
          return "app.[ext]";
        },
      },
    },
  },
});
