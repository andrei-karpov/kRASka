import { useEffect, useState } from 'react'
import { ArrowDown, ArrowUp } from 'lucide-react'
import { Dialog } from './Forms'
import { call, message, emptyRule, type Data, type Row, type Grid, type Startup, type Rule } from './api'
type Common = { close: () => void; notify: (msg: string) => void }

export function Preferences({
  initial,
  close,
  apply,
}: Common & { initial: Startup; apply: (data: Data) => Promise<void> }) {
  const [seconds, set] = useState(initial.autoRefreshSeconds)
  const [vars, edit] = useState(
    Object.entries(initial.variables)
      .map(([k, v]) => k + '=' + v)
      .join('\n'),
  )
  const [repo, change] = useState(initial.updateRepository)
  const [error, fail] = useState('')
  async function save() {
    try {
      const variables: Row = {}
      for (const line of vars.split('\n').filter((l) => l.trim())) {
        const ix = line.indexOf('='),
          name = line.slice(0, ix).trim()
        if (ix < 1 || !/^[a-zA-Z_]\w*$/.test(name)) throw Error('Формат переменной — имя=значение.')
        variables[name] = line.slice(ix + 1)
      }
      await apply({ variables, seconds, repository: repo })
      close()
    } catch (e) {
      fail(message(e))
    }
  }
  return (
    <Dialog
      compact
      title="Параметры"
      close={close}
      error={error}
      foot={
        <>
          <button onClick={close}>Отмена</button>
          <button className="primary" onClick={save}>
            Сохранить
          </button>
        </>
      }
    >
      <div className="fields">
        <label>
          Автообновление, с · 0 отключает
          <input type="number" min={0} value={seconds} onChange={(e) => set(Math.max(0, +e.target.value))} />
        </label>
        <label>
          Репозиторий обновлений
          <input value={repo} onChange={(e) => change(e.target.value)} />
        </label>
        <label className="full">
          Переменные команд · имя=значение
          <textarea
            rows={7}
            value={vars}
            onChange={(e) => edit(e.target.value)}
            placeholder="Одна переменная в строке. Не вводите пароли."
          />
        </label>
      </div>
    </Dialog>
  )
}
export function Tools({
  kind,
  initial,
  close,
  apply,
  notify,
}: Common & { kind: string; initial: Startup; apply: (data: Data) => Promise<void> }) {
  const [err, fail] = useState(''),
    [result, show] = useState(''),
    [busy, wait] = useState(false),
    [svc, name] = useState(initial.rasServiceName)
  const [step, confirm] = useState(''),
    [filter, search] = useState(''),
    [entries, log] = useState<Row[]>([])
  const [update, set] = useState<{ version: string; fileName?: string }>()
  async function task(action = '') {
    wait(true)
    fail('')
    try {
      if (kind === 'journal') {
        if (action) {
          await call('journalSave')
          notify('Журнал сохранён.')
        } else log(await call<Row[]>('journal'))
      } else if (kind === 'service') {
        const data = await call<{ description: string; configuration: string }>('service', {
          service: svc,
          action,
        })
        show(data.description + '\n' + data.configuration)
        if (svc !== initial.rasServiceName) await apply({ service: svc })
      } else if (action) {
        await call('download')
        show('Архив сохранён.')
      } else {
        const r = await call<{ update?: { version: string; fileName?: string } }>('updates', {
          repository: initial.updateRepository,
        })
        set(r.update)
        show(r.update ? 'Новая версия ' + r.update.version : 'Новых выпусков нет.')
      }
      confirm('')
    } catch (e) {
      fail(message(e))
    } finally {
      wait(false)
    }
  }
  useEffect(() => {
    if (kind !== 'service') void task()
  }, [])
  return (
    <Dialog
      title={kind === 'journal' ? 'Журнал операций' : kind === 'service' ? 'Служба RAS' : 'Обновления'}
      close={close}
      busy={busy}
      error={err}
      foot={
        <>
          {kind === 'journal' && <button onClick={() => task('save')}>Выгрузить JSONL</button>}
          {kind === 'updates' && update?.fileName && (
            <button onClick={() => task('download')}>Скачать архив</button>
          )}
          <button disabled={busy} onClick={() => task()}>
            Обновить
          </button>
          <button onClick={close}>Закрыть</button>
        </>
      }
    >
      {kind === 'journal' && (
        <>
          <input
            aria-label="Поиск по журналу"
            placeholder="Поиск по журналу"
            value={filter}
            onChange={(e) => search(e.target.value)}
          />
          {entries
            .filter((r) => JSON.stringify(r).toLowerCase().includes(filter.toLowerCase()))
            .map((r, i) => (
              <details key={i}>
                <summary>
                  {new Date(r.time).toLocaleTimeString()} · {r.server} · {r.command} · {r.outcome} ·{' '}
                  {r.milliseconds} мс
                </summary>
                <pre>{r.preview + '\n' + r.details}</pre>
              </details>
            ))}
        </>
      )}
      {kind === 'service' && (
        <>
          <label>
            Имя службы Windows
            <input
              value={svc}
              onChange={(e) => {
                name(e.target.value)
                confirm('')
              }}
            />
          </label>
          <div className="row">
            {[
              ['start', 'Запустить'],
              ['stop', 'Остановить'],
              ['restart', 'Перезапустить'],
            ].map(([key, title]) => (
              <button key={key} disabled={busy} onClick={() => confirm(key)}>
                {title}
              </button>
            ))}
          </div>
          {step && (
            <div className="review">
              Применить действие «{step}» к службе {svc}?{' '}
              <button disabled={busy} onClick={() => task(step)}>
                Подтвердить
              </button>
            </div>
          )}
        </>
      )}
      {result && <pre>{result}</pre>}
    </Dialog>
  )
}

export function Columns({
  fields,
  grid,
  label,
  close,
  save,
}: Common & { fields: string[]; grid: Grid; label: (s: string) => string; save: (g: Grid) => void }) {
  const [order, arrange] = useState(fields),
    [hidden, hide] = useState(grid.hidden),
    [stretch, fill] = useState(grid.stretch)
  function move(i: number, d: number) {
    const copy = [...order]
    copy.splice(i + d, 0, ...copy.splice(i, 1))
    arrange(copy)
  }
  return (
    <Dialog
      compact
      title="Колонки таблицы"
      close={close}
      foot={
        <>
          <button onClick={() => save({ order: [], hidden: [], widths: {}, sort: '', stretch: [] })}>
            Сбросить
          </button>
          <button onClick={close}>Отмена</button>
          <button
            disabled={order.every((f) => hidden.includes(f))}
            className="primary"
            onClick={() => save({ ...grid, hidden, order, stretch })}
          >
            Сохранить
          </button>
        </>
      }
    >
      {order.map((field, i) => (
        <div className="row" key={field}>
          <label className="tick">
            <input
              type="checkbox"
              checked={!hidden.includes(field)}
              onChange={(e) =>
                hide(e.target.checked ? hidden.filter((x) => x !== field) : [...hidden, field])
              }
            />
            {label(field)}
          </label>
          <label className="tick end">
            <input
              type="checkbox"
              checked={stretch.includes(field)}
              onChange={(e) =>
                fill(e.target.checked ? [...stretch, field] : stretch.filter((x) => x !== field))
              }
            />
            Растянуть
          </label>
          <button className="icon" title="Вверх" disabled={i === 0} onClick={() => move(i, -1)}>
            <ArrowUp />
          </button>
          <button className="icon" title="Вниз" disabled={i === order.length - 1} onClick={() => move(i, 1)}>
            <ArrowDown />
          </button>
        </div>
      ))}
    </Dialog>
  )
}

export type Schedule = {
  target: Data
  criteria: Rule
  dry: boolean
  seconds: number
  daily: string
  next: number
}
export function nextRun(seconds: number, daily: string) {
  if (!daily) return Date.now() + 1000 * seconds
  const [hour, minute] = daily.split(':').map(Number)
  const time = new Date()
  time.setHours(hour, minute, 0, 0)
  if (+time <= Date.now()) time.setDate(time.getDate() + 1)
  return +time
}
export function SessionForm({
  criteria,
  close,
  cleanup,
  change,
  run,
}: Common & {
  criteria?: Rule
  cleanup: boolean
  change: (r?: Rule) => void
  run: (r: Rule, dry: boolean, seconds: number, daily: string) => Promise<void>
}) {
  const [r, set] = useState<Rule>(
    criteria ||
      (cleanup
        ? { ...emptyRule, minSleepMinutes: 90, state: 'sleeping', excludedApps: 'Designer,BackgroundJob' }
        : emptyRule),
  )
  const [dry, mark] = useState(true),
    [scheduled, enable] = useState(false),
    [minutes, every] = useState(15),
    [daily, time] = useState('02:00'),
    [confirm, ask] = useState(false),
    [busy, wait] = useState(false),
    [error, fail] = useState('')
  function field(key: keyof Rule, label: string) {
    const number = typeof r[key] === 'number'
    return (
      <label>
        {label}
        <input
          disabled={busy}
          type={number ? 'number' : 'text'}
          min={0}
          value={r[key]}
          onChange={(e) => {
            ask(false)
            set({ ...r, [key]: number ? Math.max(0, +e.target.value) : e.target.value })
          }}
        />
      </label>
    )
  }
  function submit() {
    if (!cleanup) return change(r)
    if (r.minCurrentCallSeconds <= 0 && (r.state !== 'sleeping' || r.minSleepMinutes <= 0)) {
      fail('Задайте порог текущего вызова или время сна спящих сеансов.')
      return
    }
    if (scheduled && (!Number.isInteger(minutes) || minutes < 0 || minutes > 1440 || (!minutes && !daily))) {
      fail('Укажите интервал от 1 до 1440 минут или время суток.')
      return
    }
    if (!confirm && (!dry || scheduled)) {
      ask(true)
      return
    }
    wait(true)
    run(r, dry, scheduled ? minutes * 60 : 0, scheduled && !minutes ? daily : '')
      .catch((e) => fail(message(e)))
      .finally(() => wait(false))
  }
  return (
    <Dialog
      title={cleanup ? 'Очистка сеансов' : 'Отбор сеансов'}
      close={() => !busy && close()}
      busy={busy}
      error={error}
      foot={
        <>
          {!cleanup && <button onClick={() => change()}>Сбросить</button>}
          <button disabled={busy} onClick={close}>
            Закрыть
          </button>
          <button className="primary" disabled={busy} onClick={submit}>
            {!cleanup
              ? 'Применить'
              : confirm
                ? 'Подтвердить'
                : scheduled
                  ? 'Включить расписание'
                  : dry
                    ? 'Проверить'
                    : 'Завершить сеансы'}
          </button>
        </>
      }
    >
      <fieldset disabled={busy} onChange={() => ask(false)} className="fields">
        {field('base', 'База')}
        {field('user', 'Пользователь')}
        {field('app', 'Приложение')}
        <label>
          Состояние
          <select value={r.state} onChange={(e) => set({ ...r, state: e.target.value })}>
            <option value="all">Все</option>
            <option value="sleeping">Спящие</option>
            <option value="active">Активные</option>
            <option value="long">Выполняющие вызов</option>
          </select>
        </label>
        {field('minSleepMinutes', 'Сон, мин')}
        {field('minCurrentCallSeconds', 'Текущий вызов, с')}
        {field('excludedUsers', 'Исключить пользователей')}
        {field('excludedBases', 'Исключить базы')}
        {field('excludedApps', 'Исключить приложения')}
        {cleanup && (
          <>
            <label className="tick">
              <input type="checkbox" checked={scheduled} onChange={(e) => enable(e.target.checked)} />
              Расписание в открытой консоли
            </label>
            {scheduled && (
              <>
                <label>
                  Интервал, минут · 0 для времени суток
                  <input
                    type="number"
                    min="0"
                    max="1440"
                    value={minutes}
                    onChange={(e) => every(+e.target.value)}
                  />
                </label>
                <label>
                  Ежедневно в
                  <input
                    disabled={minutes !== 0}
                    type="time"
                    value={daily}
                    onChange={(e) => time(e.target.value)}
                  />
                </label>
              </>
            )}
            <label className="tick">
              <input type="checkbox" checked={dry} onChange={(e) => mark(e.target.checked)} />
              Проверка без завершения
            </label>
          </>
        )}
      </fieldset>
      {confirm && (
        <div className="review">
          {dry ? 'Проверять' : 'Завершать'} все подходящие сеансы{' '}
          {scheduled ? (minutes ? 'с интервалом ' + minutes + ' мин' : 'ежедневно в ' + daily) : 'однократно'}
          ?
        </div>
      )}
    </Dialog>
  )
}
