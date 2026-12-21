import { useEffect, useRef, useState, type ReactNode } from 'react'
import { FolderOpen, LoaderCircle, X, Eye, EyeOff } from 'lucide-react'
import {
  call,
  choose,
  pickProfileHash,
  type ProfileHash,
  type HashKind,
  ticket,
  cancel,
  message,
  IB,
  PF,
  type Row,
  type Bookmark,
  type Settings,
  type Data,
  type Client,
  type Properties,
  type Field,
  type Auth,
} from './api'

export function Dialog({
  title,
  close,
  children,
  foot,
  error = '',
  busy = false,
  compact = false,
}: {
  title: string
  close: () => void
  children: ReactNode
  foot?: ReactNode
  error?: string
  busy?: boolean
  compact?: boolean
}) {
  const area = useRef<HTMLDivElement>(null)
  useEffect(() => {
    const last = document.activeElement
    const node = area.current!
    const background = [...node.closest('.shell')!.children].filter(
      (e) => e !== node.parentElement,
    ) as HTMLElement[]
    for (const element of background) element.inert = true
    ;(node.querySelector<HTMLElement>('[autofocus], [data-focus=true]') || node).focus()
    return () => {
      for (const element of background) element.inert = false
      if (last instanceof HTMLElement) last.focus()
    }
  }, [])
  return (
    <div className="shade">
      <div
        tabIndex={-1}
        ref={area}
        role="dialog"
        aria-modal="true"
        aria-label={title}
        className={'dialog ' + (compact ? 'compact' : '')}
        onKeyDown={(e) => {
          if (e.key === 'Escape') {
            e.stopPropagation()
            close()
          }
          if (e.key === 'Tab') {
            const els = [...area.current!.querySelectorAll<HTMLElement>('*')].filter(
              (el) => el.tabIndex >= 0 && !el.matches(':disabled'),
            )
            if (!els.length) return
            if (
              e.shiftKey &&
              (document.activeElement === els[0] || document.activeElement === e.currentTarget)
            ) {
              e.preventDefault()
              els.at(-1)?.focus()
            } else if (!e.shiftKey && document.activeElement === els.at(-1)) {
              e.preventDefault()
              els[0].focus()
            }
          }
        }}
      >
        <header>
          <h2 title={title}>{title}</h2>
          <button className="icon end" title="Закрыть" onClick={close}>
            <X />
          </button>
        </header>
        <div className="body">{children}</div>
        {busy && (
          <div role="status">
            <LoaderCircle className="spin" />
            Выполняется операция…
          </div>
        )}
        {error && <div role="alert">{error}</div>}
        <div className="foot">{foot || <button onClick={close}>Закрыть</button>}</div>
      </div>
    </div>
  )
}

function Tabs({ items, value, change }: { items: string[]; value: string; change: (s: string) => void }) {
  return (
    <div className="tabs" role="tablist">
      {items.map((label) => (
        <button key={label} role="tab" aria-selected={value === label} onClick={() => change(label)}>
          {label}
        </button>
      ))}
    </div>
  )
}
function Secret({
  label,
  value,
  stored,
  onChange,
  focus = false,
}: {
  label: string
  value: string
  stored?: boolean
  focus?: boolean
  onChange: (s: string) => void
}) {
  const [visible, show] = useState(false)
  return (
    <div className="file">
      <label>
        {label}
        <input
          type={visible ? 'text' : 'password'}
          autoComplete="new-password"
          data-focus={focus}
          placeholder={stored ? '••••••••' : ''}
          value={value}
          onChange={(e) => onChange(e.target.value)}
        />
      </label>
      <button
        className="icon"
        title={visible ? 'Скрыть пароль' : 'Показать пароль'}
        onClick={() => show(!visible)}
      >
        {visible ? <EyeOff /> : <Eye />}
      </button>
    </div>
  )
}

type Common = { close: () => void; notify: (s: string) => void }
export function ServerForm({
  bookmark,
  copy,
  tools,
  windows,
  close,
  save,
  abort,
  connecting,
  addTool,
}: Common & {
  bookmark?: Bookmark
  copy: boolean
  tools: Client[]
  windows: boolean
  save: (data: Data, connect: boolean) => Promise<Bookmark>
  abort: (id: string) => void
  connecting: boolean
  addTool: (t: Client) => void
}) {
  const ras = (p: string) => p.replace(/rac(\.exe)?$/i, 'ras$1')
  const [saved, setSaved] = useState(copy ? undefined : bookmark)
  const [name, setName] = useState((bookmark?.name ?? '') + (copy ? ' — копия' : ''))
  const [config, set] = useState<Settings>(() => ({
    ...{
      racPath: tools[0]?.path || '',
      rasPath: ras(tools[0]?.path || ''),
      endpoint: '127.0.0.1:1545',
      agentEndpoint: 'localhost:1540',
      useWindowsAuthentication: false,
      launchLocalRas: false,
      clusterUser: '',
      agentUser: '',
      clusterKey: '',
      agentKey: '',
    },
    ...bookmark?.settings,
  }))
  const [reserves, reserve] = useState(bookmark?.reserveEndpoints.join(', ') || '')
  const missingAgent = saved && !saved.settings.agentKey && saved.settings.agentUser && !saved.agentStored
  const missingCluster =
    saved && !saved.settings.clusterKey && saved.settings.clusterUser && !saved.clusterStored
  const [tab, go] = useState(missingAgent && !missingCluster ? 'Агент' : 'Кластер')
  const [remember, keep] = useState(saved?.savePasswords ?? false)
  const [pwd, change] = useState<Row>({})
  const [modes, mode] = useState<Row>({
    cluster: config.clusterKey ? 'key' : config.clusterUser ? 'pass' : 'none',
    agent: config.agentKey ? 'key' : config.agentUser ? 'pass' : 'none',
  })
  const [busy, wait] = useState(false),
    [error, fail] = useState(''),
    [status, info] = useState('')
  const com = config.useWindowsAuthentication
  const side = tab === 'Кластер' ? 'cluster' : 'agent'
  const user = side === 'agent' ? 'agentUser' : 'clusterUser',
    key = side === 'agent' ? 'agentKey' : 'clusterKey'
  const select = async (what: 'rac' | 'ras' | 'key') => {
    try {
      if (what === 'rac') {
        const tool = await choose()
        if (tool) {
          addTool(tool)
          set({ ...config, racPath: tool.path, rasPath: ras(tool.path) })
        }
      } else {
        const path = await call<string>(what === 'key' ? 'pickKey' : 'pickRas')
        set({ ...config, [what === 'key' ? key : 'rasPath']: path })
      }
    } catch (e) {
      fail(message(e))
    }
  }
  async function submit(connect: boolean) {
    if (busy || connecting) return
    wait(true)
    fail('')
    info('')
    try {
      const settings = { ...config, launchLocalRas: !com && config.launchLocalRas }
      for (const type of ['cluster', 'agent'] as const) {
        const label = type === 'cluster' ? 'Кластер' : 'Агент'
        if (
          !com &&
          modes[type] !== 'none' &&
          !config[type === 'cluster' ? 'clusterUser' : 'agentUser'].trim()
        ) {
          go(label)
          throw Error('Заполните имя администратора.')
        }
        if (!com && modes[type] === 'key' && !config[type === 'cluster' ? 'clusterKey' : 'agentKey']) {
          go(label)
          throw Error('Выберите файл ключа.')
        }
        if (com || modes[type] === 'none') Object.assign(settings, { [type + 'User']: '' })
        if (com || modes[type] !== 'key') Object.assign(settings, { [type + 'Key']: '' })
      }
      const b = await save(
        {
          id: saved?.id || '',
          name,
          settings,
          remember,
          reserves: reserves.split(/[,;\n]/),
          agentPassword: pwd.agent,
          clusterPassword: pwd.cluster,
        },
        connect,
      )
      setSaved(b)
      info(connect ? 'Подключение установлено.' : 'Настройки сохранены.')
      change({})
      if (!connect) close()
    } catch (e) {
      if (e instanceof Error && 'server' in e) setSaved(e.server as Bookmark)
      fail(message(e))
    } finally {
      wait(false)
    }
  }
  return (
    <Dialog
      title={saved ? 'Настройки сервера · ' + saved.name : 'Новый сервер'}
      close={close}
      error={error}
      busy={busy || connecting}
      foot={
        <>
          {!com && (
            <label className="tick">
              <input type="checkbox" checked={remember} onChange={(e) => keep(e.target.checked)} />
              Сохранять пароли
            </label>
          )}
          <button onClick={close}>Закрыть</button>
          <button disabled={busy || connecting} onClick={() => submit(false)}>
            Сохранить
          </button>
          {busy || connecting ? (
            <button onClick={() => abort(saved?.id || '')}>Отменить</button>
          ) : (
            <button className="primary" onClick={() => submit(true)}>
              Подключить
            </button>
          )}
        </>
      }
    >
      <fieldset
        className="identity"
        disabled={busy || connecting}
        onKeyDown={(e) => {
          if (e.key === 'Enter' && e.target instanceof HTMLInputElement) void submit(true)
        }}
      >
        <div className="triple">
          <label>
            Имя сервера
            <input
              value={name}
              onChange={(e) => setName(e.target.value)}
              placeholder="По адресу подключения"
            />
          </label>
          <label>
            Способ подключения
            <select
              value={com ? 'com' : 'rac'}
              onChange={(e) => set({ ...config, useWindowsAuthentication: e.target.value === 'com' })}
            >
              <option value="rac">RAS</option>
              {windows && <option value="com">Windows / COM</option>}
            </select>
          </label>
          <label>
            {com ? 'Адрес агента' : 'Адрес RAS'} · сервер:порт
            <input
              value={com ? config.agentEndpoint : config.endpoint}
              onChange={(e) => set({ ...config, [com ? 'agentEndpoint' : 'endpoint']: e.target.value })}
            />
          </label>
        </div>
        <div className="minor">
          {status ||
            (com
              ? 'Текущая учётная запись Windows'
              : 'Платформа ' + (tools.find((t) => t.path === config.racPath)?.version || 'не выбрана'))}
        </div>
        {com ? (
          <p>
            Для входа нужен зарегистрированный V83.COMConnector x64 и привязка текущей учётной записи к
            администратору. Реквизиты ИБ задаются в свойствах базы.
          </p>
        ) : (
          <>
            <Tabs value={tab} change={go} items={['Кластер', 'Агент', 'Платформа и RAS']} />
            {tab === 'Платформа и RAS' ? (
              <div className="fields">
                <div className="file full">
                  <label>
                    Клиент RAC
                    <select
                      value={config.racPath}
                      onChange={(e) =>
                        set({ ...config, racPath: e.target.value, rasPath: ras(e.target.value) })
                      }
                    >
                      {!tools.some((t) => t.path === config.racPath) && (
                        <option value={config.racPath}>{config.racPath || 'Выберите RAC'}</option>
                      )}
                      {tools.map((t) => (
                        <option key={t.id} value={t.path}>
                          {t.version} · {t.path}
                        </option>
                      ))}
                    </select>
                  </label>
                  <button className="icon" title="Выбрать файл RAC" onClick={() => select('rac')}>
                    <FolderOpen />
                  </button>
                </div>
                <label className="tick full">
                  <input
                    type="checkbox"
                    checked={config.launchLocalRas}
                    onChange={(e) => set({ ...config, launchLocalRas: e.target.checked })}
                  />
                  Запускать локальный RAS
                </label>
                {config.launchLocalRas ? (
                  <>
                    <label>
                      Адрес агента 1С
                      <input
                        value={config.agentEndpoint}
                        onChange={(e) => set({ ...config, agentEndpoint: e.target.value })}
                      />
                    </label>
                    <div className="file">
                      <label>
                        Файл RAS
                        <input value={config.rasPath} readOnly />
                      </label>
                      <button className="icon" title="Выбрать RAS" onClick={() => select('ras')}>
                        <FolderOpen />
                      </button>
                    </div>
                  </>
                ) : (
                  <label className="full">
                    Резервные адреса RAS через запятую
                    <input
                      value={reserves}
                      onChange={(e) => reserve(e.target.value)}
                      placeholder="server-2:1545, server-3:1545"
                    />
                  </label>
                )}
              </div>
            ) : (
              <div key={side}>
                <div className="authhead">
                  <strong>{side === 'cluster' ? 'Администратор кластера' : 'Администратор агента'}</strong>
                  <select
                    aria-label="Способ авторизации"
                    value={modes[side]}
                    onChange={(e) => mode({ ...modes, [side]: e.target.value })}
                  >
                    <option value="none">Без учётных данных</option>
                    <option value="pass">Логин и пароль</option>
                    <option value="key">Приватный ключ</option>
                  </select>
                </div>
                {modes[side] !== 'none' && (
                  <div className="fields">
                    <label>
                      Имя администратора
                      <input
                        value={config[user]}
                        onChange={(e) => set({ ...config, [user]: e.target.value })}
                      />
                    </label>
                    {modes[side] === 'pass' ? (
                      <Secret
                        label="Пароль"
                        focus={!!(side === 'cluster' ? missingCluster : missingAgent)}
                        stored={side === 'cluster' ? saved?.clusterStored : saved?.agentStored}
                        value={pwd[side] || ''}
                        onChange={(v) => change({ ...pwd, [side]: v })}
                      />
                    ) : (
                      <div className="file">
                        <label>
                          Приватный ключ
                          <input value={config[key]} readOnly />
                        </label>
                        <button className="icon" title="Выбрать ключ" onClick={() => select('key')}>
                          <FolderOpen />
                        </button>
                      </div>
                    )}
                  </div>
                )}
                <p className="minor">
                  {side === 'cluster'
                    ? 'Управление базами, сеансами и объектами кластера.'
                    : 'Администрирование центрального сервера, создание и изменение кластеров.'}
                </p>
              </div>
            )}
          </>
        )}
      </fieldset>
    </Dialog>
  )
}

export function ProfileImport({
  context,
  initial,
  close,
  done,
}: Common & { context: Data; initial: string; done: (s: string) => void }) {
  const [update, mode] = useState(!!initial),
    [name, rename] = useState(initial)
  const [plan, show] = useState<{ summary: string; handle: string; noChanges: boolean }>()
  const [busy, wait] = useState(false),
    [err, fail] = useState('')
  async function submit() {
    wait(true)
    fail('')
    try {
      if (!plan) show(await call('profilePlan', { ...context, section: PF, update, name }))
      else done(await call('profileApply', { ...context, section: PF, backup: update, handle: plan.handle }))
    } catch (e) {
      fail(message(e))
      show(undefined)
    } finally {
      wait(false)
    }
  }
  return (
    <Dialog
      compact
      title="Загрузить профиль из JSON"
      close={() => !busy && close()}
      error={err}
      busy={busy}
      foot={
        <>
          <button disabled={busy} onClick={close}>
            Закрыть
          </button>
          <button className="primary" disabled={busy || !name.trim() || plan?.noChanges} onClick={submit}>
            {!plan ? 'Выбрать JSON и проверить' : update ? 'Сохранить копию и применить' : 'Создать профиль'}
          </button>
        </>
      }
    >
      <div className="fields">
        <label>
          Действие
          <select
            disabled={busy}
            value={update ? 'update' : 'new'}
            onChange={(e) => {
              mode(e.target.value === 'update')
              show(undefined)
            }}
          >
            <option value="new">Создать</option>
            <option value="update">Обновить</option>
          </select>
        </label>
        <label>
          Имя профиля
          <input
            disabled={busy}
            value={name}
            onChange={(e) => {
              rename(e.target.value)
              show(undefined)
            }}
          />
        </label>
      </div>
      {plan ? (
        <pre>{plan.summary}</pre>
      ) : (
        <p>
          JSON задаёт полное состояние. Отсутствующие записи будут удалены. Перед обновлением потребуется
          отдельный файл резервной копии.
        </p>
      )}
    </Dialog>
  )
}
function Flag({ f, value, change }: { f: Field; value?: string; change: (v: string) => void }) {
  return (
    <label title={f.description} className="tick">
      <input
        type="checkbox"
        disabled={f.locked}
        checked={value === f.yes}
        ref={(el) => {
          if (el) el.indeterminate = value !== f.yes && value !== f.no
        }}
        onChange={(e) => change((e.target.checked ? f.yes : f.no)!)}
      />
      {f.label}
    </label>
  )
}
export function PropertiesForm({
  context,
  initial,
  title,
  physical,
  manual,
  close,
  done,
  commands,
}: Common & {
  context: Data
  initial?: Row
  title: string
  physical?: boolean
  manual?: boolean
  done: (s: string) => void
  commands: string[]
}) {
  const [command, pick] = useState(
    manual ? (commands.includes('agent version') ? 'agent version' : commands[0] || '') : '',
  )
  const base = context.section === IB && !!initial && !manual
  const [props, properties] = useState<Properties>(),
    [tab, go] = useState(''),
    [values, set] = useState<Row>({})
  const [auth, creds] = useState<Auth>({ user: '', remember: false, stored: false }),
    [password, secret] = useState<string>()
  const [busy, wait] = useState(false),
    [err, fail] = useState(''),
    [preview, display] = useState(''),
    [blocked, block] = useState(false)
  const [result, output] = useState('')
  const [needle, find] = useState('')
  const [libraries, listLibraries] = useState<ProfileHash[]>([])
  const [sourceName, setSourceName] = useState('')
  const hashKind: HashKind | undefined = (
    manual ? command === 'profile acl module update' : context.section === 'profile acl module list'
  )
    ? 'module'
    : (manual ? command === 'profile acl addin update' : context.section === 'profile acl addin list')
      ? 'addin'
      : undefined
  const [round, again] = useState(0)
  const reload = () => again((n) => n + 1)
  const filter = manual
    ? commands.filter((x) => x.includes(needle) && !commands.some((c) => c.startsWith(x + ' ')))
    : []
  useEffect(() => {
    let alive = true
    const req = ticket()
    let loading = true
    wait(true)
    fail('')
    properties(undefined)
    listLibraries([])
    setSourceName('')
    set({})
    display('')
    output('')
    block(false)
    async function load() {
      if (base) {
        const settings = await call<Auth>('ibAuth', { ...context, row: initial })
        if (!alive) return
        creds(settings)
      }
      const model = await call<Properties>('properties', { ...context, row: initial, command }, req)
      if (alive) {
        properties(model)
        go(model.fields[0]?.group || 'Основное')
      }
    }
    load()
      .catch((e) => {
        if (alive) {
          fail(message(e))
          if (base) go('Авторизация')
        }
      })
      .finally(() => {
        loading = false
        if (alive) wait(false)
      })
    return () => {
      alive = false
      if (loading) void cancel(req).catch(() => {})
    }
  }, [round, command])
  const tabs = [...new Set((props?.fields || []).map((f) => f.group))]
  if (base) tabs.push('Авторизация')
  const visible = (props?.fields || []).filter((f) => f.group === tab)
  const isAuth = tab === 'Авторизация'
  const model = { ...context, command, physical, row: props?.row, values }
  const submit = async (what: 'preview' | 'save' | 'auth') => {
    if (libraries.length) return
    wait(true)
    fail('')
    try {
      if (what === 'auth') {
        await call('baseAuth', { ...context, baseId: initial?.infobase, ...auth, password })
        secret(undefined)
        reload()
        return
      }
      if (what === 'preview') {
        display(await call<string>('preview', model))
        return
      }
      if (!preview) {
        display(await call<string>('preview', model))
        return
      }
      const msg = await call<string>('save', model)
      if (manual) {
        output(msg || 'Команда выполнена.')
        display('')
      } else done(msg)
    } catch (e) {
      fail(message(e))
      if (what === 'save' && preview) block(true)
    } finally {
      wait(false)
    }
  }
  const change = (name: string, value: string) => {
    set((previous) => ({ ...previous, [name]: value }))
    display('')
    output('')
  }
  const applyHash = (item: ProfileHash) => {
    listLibraries([])
    setSourceName(item.name)
    change('hash', item.hash)
  }
  async function chooseFile(kind: HashKind) {
    wait(true)
    fail('')
    try {
      const options = await pickProfileHash(kind)
      if (!options?.length) return
      if (options.length === 1) applyHash(options[0])
      else {
        display('')
        listLibraries(options)
      }
    } catch (e) {
      fail(message(e))
    } finally {
      wait(false)
    }
  }
  return (
    <Dialog
      title={title}
      close={() => {
        if (!busy || !props) close()
      }}
      busy={busy}
      error={err}
      foot={
        <>
          <button onClick={reload} disabled={busy}>
            Перечитать
          </button>
          <button disabled={busy && !!props} onClick={close}>
            Закрыть
          </button>
          {isAuth ? (
            <button disabled={busy} className="primary" onClick={() => submit('auth')}>
              Прочитать свойства
            </button>
          ) : (
            props &&
            !props.readOnly && (
              <>
                {!preview && (
                  <button disabled={busy || blocked || !!libraries.length} onClick={() => submit('preview')}>
                    Команда
                  </button>
                )}
                <button
                  className="primary"
                  disabled={busy || blocked || !!libraries.length}
                  onClick={() => submit('save')}
                >
                  {preview
                    ? physical
                      ? 'Создать базу СУБД'
                      : manual
                        ? 'Выполнить'
                        : 'Подтвердить'
                    : manual
                      ? 'Предпросмотр'
                      : 'Сохранить'}
                </button>
              </>
            )
          )}
        </>
      }
    >
      {manual && (
        <div className="fields">
          <label>
            Поиск команды
            <input value={needle} onChange={(e) => find(e.target.value)} />
          </label>
          <label>
            Команда RAC
            <select
              value={command}
              onChange={(e) => {
                display('')
                pick(e.target.value)
              }}
            >
              {Array.from(new Set([command, ...filter])).map((v) => (
                <option key={v}>{v}</option>
              ))}
            </select>
          </label>
        </div>
      )}
      {manual && props?.help && <p className="minor">{props.help}</p>}
      <Tabs value={tab} change={go} items={tabs} />
      {isAuth ? (
        <div className="fields">
          <label>
            Администратор ИБ
            <input value={auth.user} onChange={(e) => creds({ ...auth, user: e.target.value })} />
          </label>
          <Secret label="Пароль ИБ" value={password || ''} stored={auth.stored} onChange={secret} />
          <label className="tick">
            <input
              type="checkbox"
              checked={auth.remember}
              onChange={(e) => creds({ ...auth, remember: e.target.checked })}
            />
            Сохранять пароли
          </label>
        </div>
      ) : (
        <fieldset disabled={busy || blocked} className="fields">
          {visible.map((f) => {
            const value = values[f.name] ?? f.value
            const edit = (v: string) => change(f.name, v)
            if (f.yes || f.isFlag)
              return (
                <Flag
                  key={f.name}
                  f={f.isFlag ? { ...f, yes: '\u0001', no: '' } : f}
                  value={f.isFlag ? value || '' : value}
                  change={edit}
                />
              )
            const common = { value: value ?? '', disabled: f.locked, title: f.description || f.name }
            const label = f.label + (f.required ? ' *' : '')
            if (f.secret) return <Secret key={f.name} value={value || ''} label={label} onChange={edit} />
            if (f.name === 'hash' && hashKind && !f.locked && !props?.readOnly) {
              const hint =
                hashKind === 'module'
                  ? 'Выбрать внешнюю обработку EPF или отчёт ERF'
                  : 'Выбрать библиотеку DLL, SO или ZIP внешней компоненты'
              return (
                <div key={f.name} className="full hash-field">
                  <div className="file">
                    <label>
                      {label}
                      <input
                        {...common}
                        readOnly={!!libraries.length}
                        placeholder={f.syntax}
                        onChange={(e) => {
                          setSourceName('')
                          edit(e.target.value)
                        }}
                      />
                    </label>
                    <button type="button" title={hint} onClick={() => chooseFile(hashKind)}>
                      <FolderOpen />
                      Из файла…
                    </button>
                  </div>
                  {libraries.length > 0 ? (
                    <div className="file">
                      <label>
                        Библиотека в архиве
                        <select value="" onChange={(e) => applyHash(libraries[Number(e.target.value)])}>
                          <option value="" disabled>
                            Выберите библиотеку для нужной платформы
                          </option>
                          {libraries.map((lib, i) => (
                            <option value={i} key={i}>
                              {lib.name}
                            </option>
                          ))}
                        </select>
                      </label>
                      <button
                        type="button"
                        title="Отменить выбор библиотеки"
                        className="icon"
                        onClick={() => listLibraries([])}
                      >
                        <X />
                      </button>
                    </div>
                  ) : (
                    sourceName && (
                      <div className="hash-source" aria-live="polite" title={sourceName}>
                        {value === f.value ? 'Хеш совпадает' : 'Хеш вычислен'} · {sourceName}
                      </div>
                    )
                  )}
                </div>
              )
            }
            return (
              <label key={f.name} className={f.fullWidth ? 'full' : ''} title={f.name}>
                {label}
                {f.choices.length && !f.locked ? (
                  <select {...common} onChange={(e) => edit(e.target.value)}>
                    {Array.from(new Set(['', ...f.choices, value || ''])).map((v) => (
                      <option value={v} key={v}>
                        {v || '—'}
                      </option>
                    ))}
                  </select>
                ) : f.name === 'descr' || f.name === 'denied-message' ? (
                  <textarea {...common} onChange={(e) => edit(e.target.value)} />
                ) : (
                  <input {...common} placeholder={f.syntax} onChange={(e) => edit(e.target.value)} />
                )}
              </label>
            )
          })}
        </fieldset>
      )}
      {preview && (
        <div className="review">
          <b>
            {physical
              ? 'Будет создана физическая база данных.'
              : manual
                ? 'Проверьте параметры и последствия команды.'
                : 'Подтвердите изменения.'}
          </b>
          <pre>{preview}</pre>
        </div>
      )}
      {result && <pre>{result}</pre>}
    </Dialog>
  )
}
export function Ask({
  title,
  text,
  action,
  close,
  run,
}: {
  title: string
  text: string
  action: string
  close: () => void
  run: () => Promise<void>
}) {
  const [busy, wait] = useState(false),
    [error, fail] = useState('')
  return (
    <Dialog
      compact
      title={title}
      close={() => !busy && close()}
      busy={busy}
      error={error}
      foot={
        <>
          <button disabled={busy} onClick={close}>
            Отмена
          </button>
          <button
            className="primary"
            disabled={busy}
            onClick={() => {
              wait(true)
              run()
                .catch((e) => fail(message(e)))
                .finally(() => wait(false))
            }}
          >
            {action}
          </button>
        </>
      }
    >
      <p style={{ whiteSpace: 'pre-wrap' }}>{text}</p>
    </Dialog>
  )
}
