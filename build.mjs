import fs from "fs";
import path from "path";
import archiver from "archiver";
import config from "./build.json" with { "type": "json" };

const tmpDir = "tmp";
const distDir = "dist";
const outZip = path.join(distDir, `${config.info.name}-${config.info.version}.zip`);

function ensureCleanDir(dir) {
  if (fs.existsSync(dir)) fs.rmSync(dir, { recursive: true });
  fs.mkdirSync(dir, { recursive: true });
}

function copyFileOrDir(src, dest) {
  const stat = fs.statSync(src);
  if (stat.isDirectory()) {
    fs.mkdirSync(dest, { recursive: true });
    for (const item of fs.readdirSync(src)) {
      copyFileOrDir(path.join(src, item), path.join(dest, item));
    }
  } else {
    fs.mkdirSync(path.dirname(dest), { recursive: true });
    fs.copyFileSync(src, dest);
  }
}

function zipDirectory(sourceDir, outPath) {
  const archive = archiver("zip", { zlib: { level: 9 } });
  const stream = fs.createWriteStream(outPath);

  return new Promise((resolve, reject) => {
    archive.directory(sourceDir, false).on("error", reject).pipe(stream);
    stream.on("close", resolve);
    archive.finalize();
  });
}

console.log(`Bundling ${config.info.name} v${config.info.version}...`);

ensureCleanDir(tmpDir);
if (!fs.existsSync(distDir)) fs.mkdirSync(distDir);

for (const [src, destKey] of Object.entries(config.files)) {
  const destRoot = config.dest[destKey];
  if (!destRoot) throw new Error(`Unknown dest key: ${destKey}`);

  const destPath = path.join(tmpDir, destRoot);
  copyFileOrDir(src, path.join(destPath, path.basename(src)));
}

await zipDirectory(tmpDir, outZip);
console.log(`Wrote: ${outZip}`);
