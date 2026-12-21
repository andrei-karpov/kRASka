// The page runs the React functional adapter in an isolated headless process.
import { build } from 'vite'
import { resolve } from 'node:path'
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs'
import { spawnSync } from 'node:child_process'
import { pathToFileURL } from 'node:url'
const out = resolve('../.cache/layout')
mkdirSync(out, { recursive: true })
await build({
  configFile: false,
  logLevel: 'error',
  build: {
    outDir: out,
    emptyOutDir: false,
    lib: {
      entry: resolve('testing/render.tsx'),
      formats: ['iife'],
      name: 'Fixture',
      fileName: () => 'preview.js',
      cssFileName: 'preview',
    },
    cssCodeSplit: false,
  },
  define: { 'process.env.NODE_ENV': '"production"' },
})
const html = resolve(out, 'preview.html')
writeFileSync(
  html,
  '<!doctype html><meta charset="utf-8"><title>WAIT</title><style>' +
    readFileSync(resolve(out, 'preview.css'), 'utf8') +
    '</style><div id="root"></div><script src="preview.js"></script>',
)
const cmd =
  process.env.CHROME ||
  (process.platform === 'win32' ? 'C:/Program Files/Google/Chrome/Application/chrome.exe' : 'chromium')
let issues = 0
for (const scene of ['settings', 'platform', 'tree', 'base', 'counter', 'module', 'addin']) {
  for (const [w, h, mode] of [
    [1440, 900, 'dark'],
    [1000, 620, 'light'],
    [740, 480, 'dark'],
    [820, 540, 'light'],
  ]) {
    const label = scene + '-' + mode + '-' + w
    const p = spawnSync(
      cmd,
      [
        '--headless=new',
        '--disable-gpu',
        '--disable-background-networking',
        '--no-default-browser-check',
        '--no-first-run',
        '--disable-extensions',
        '--user-data-dir=' + resolve(out, 'profile'),
        '--window-size=' + w + ',' + h,
        '--virtual-time-budget=2600',
        '--dump-dom',
        '--screenshot=' + resolve(out, label + '.png'),
        pathToFileURL(html).href + '#' + scene + '-' + mode,
      ],
      { encoding: 'utf8', timeout: 20000, windowsHide: true, maxBuffer: 1600000 },
    )
    const status = p.stdout?.match(/<title>(.*?)<\/title>/)?.[1]
    console.log(label, status || 'No output')
    if (!status?.startsWith('OK ')) {
      issues++
      if (p.status) console.log(p.stderr?.slice(-250))
    }
  }
}
if (issues) process.exitCode = 1
