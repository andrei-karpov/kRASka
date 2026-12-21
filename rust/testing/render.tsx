// Static render fixture for headless Chromium. Never loaded by the application.
import { createRoot } from 'react-dom/client'
import App from '../src/App'
import '../src/style.css'
import { handler, settings, saved } from './fixture'
const [scene, theme] = location.hash.slice(1).split('-')
settings.theme = theme === 'light' ? 'Light' : 'Dark'
Object.assign(window, { __TAURI_INTERNALS__: { invoke: handler } })
const tick = () => new Promise((resolve) => setTimeout(resolve, 30))
async function click(selector: string, name: string) {
  for (let i = 0; i < 30; i++) {
    const el = Array.from(document.querySelectorAll<HTMLElement>(selector)).find(
      (e) => e.title === name || e.textContent?.trim() === name,
    )
    if (el && !el.matches(':disabled')) {
      el.click()
      await tick()
      return
    }
    await tick()
  }
  throw Error('Missing ' + name)
}
async function render() {
  createRoot(document.getElementById('root')!).render(<App />)
  await tick()
  if (scene === 'settings' || scene === 'platform') {
    await click('button', 'Настройки сервера')
    for (let i = 0; i < 20 && !document.querySelector('[aria-label="Способ авторизации"]'); i++) await tick()
    if (scene === 'platform') {
      await click('button', 'Платформа и RAS')
      await click('label', 'Запускать локальный RAS')
    } else {
      const select = document.querySelector<HTMLSelectElement>('[aria-label="Способ авторизации"]')!
      select.value = 'pass'
      select.dispatchEvent(new Event('change', { bubbles: true }))
    }
  } else {
    await click('button', 'Подключить')
    await click('nav button', 'Локальный кластер')
    if (scene === 'module' || scene === 'addin') {
      await click('nav button', 'Профили безопасности')
      await click('nav button', 'Профиль ограничений')
      await click('nav button', scene === 'module' ? 'Внешние модули' : 'Внешние компоненты')
      await click('td', scene === 'module' ? 'Отчёт' : 'Сканер')
      await click('button', 'Свойства')
      await click('button', 'Из файла…')
      if (scene === 'addin' && !document.querySelector('.hash-field select'))
        throw Error('Library selector missing')
      if (scene === 'module' && !document.querySelector('.hash-source')) throw Error('Checksum missing')
    }
    if (scene === 'tree' || scene === 'base') {
      await click('nav button', 'Информационные базы')
      await click('nav button', 'Зарплата и управление персоналом')
      if (scene === 'tree') await click('nav button', 'Информационные базы')
      else {
        await click('button', 'Свойства')
        await click('button', 'Авторизация')
      }
    }
    if (scene === 'counter') {
      await click('nav button', 'Счётчики потребления')
      await click('nav button', 'Длительность вызовов')
      await click('button', 'Свойства')
      await click('button', 'Показатели')
    }
  }
  await tick()
  const issues = []
  for (const el of document.querySelectorAll<HTMLElement>(
    '.dialog,.foot,main,.toolbar,.fields,.node,.actions,.body,.authhead,.triple,.hash-field,.hash-field .file,aside',
  )) {
    if (el.scrollWidth > el.clientWidth + 2)
      issues.push(el.className + ' overflow ' + el.scrollWidth + '/' + el.clientWidth)
  }
  if (scene === 'settings' || scene === 'platform') {
    const body = document.querySelector('.body')!
    if (body.scrollHeight > body.clientHeight + 1)
      issues.push('connection-card-scroll ' + body.scrollHeight + '/' + body.clientHeight)
  }
  const foot = document.querySelector('.foot')
  if (foot && foot.getBoundingClientRect().bottom > innerHeight) issues.push('footer')
  document.title = issues.length ? 'FAIL ' + issues.join(',') : 'OK ' + saved.name
}
render().catch((e) => {
  document.title = 'FAIL ' + e.message
})
