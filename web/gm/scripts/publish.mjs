import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const src = path.join(root, 'dist', 'index.html');
const dst = path.resolve(root, '..', '..', 'Resources', 'Gm', 'index.html');

if (!fs.existsSync(src)) {
  console.error('Build output missing:', src);
  process.exit(1);
}

const html = fs.readFileSync(src, 'utf8');
if (!html.includes('/api/gm')) {
  console.warn('Warning: built HTML does not appear to include the GM client bundle.');
}

fs.mkdirSync(path.dirname(dst), { recursive: true });
fs.copyFileSync(src, dst);
const size = fs.statSync(dst).size;
console.log(`Published single-file GM UI -> ${dst} (${(size / 1024).toFixed(1)} KB)`);
