// Runs in the bundled WebView only when explicitly started with --check-startup.
(() => {
  let phase = 0
  const started = Date.now()
  const finish = code => {
    clearInterval(timer)
    document.title = 'kraska-probe-' + code
  }
  const timer = setInterval(() => {
    if (Date.now() - started > 24000) return finish(80 + phase)
    const find = selector => document.querySelector(selector)
    if (phase === 0) {
      if (!find('footer')?.textContent.includes('Серверов · 0') || !find('nav .node')) return
      const add = find('main .empty button')
      if (!add || add.disabled) return
      phase++
      add.click()
    } else if (phase === 1) {
      const platform = [...document.querySelectorAll('[role=tab]')].find(t => t.textContent === 'Платформа и RAS')
      if (!platform) return
      phase++
      platform.click()
    } else if (phase === 2) {
      const card = find('.dialog')
      if (!card || !card.textContent.includes('Запускать локальный RAS')) return
      const box = card.getBoundingClientRect()
      if (box.width <= 0 || box.left < 0 || box.right > innerWidth + 1 || box.bottom > innerHeight + 1) return finish(84)
      phase++
      card.querySelector('button[title="Закрыть"]').click()
    } else if (!find('.dialog') && find('main .empty button')) {
      finish(0)
    }
  }, 50)
})()
