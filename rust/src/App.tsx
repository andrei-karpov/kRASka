import { useEffect, useRef, useState, type MouseEvent, type ReactNode } from 'react'
import {
  ArrowDown,
  ArrowUp,
  ChartColumn,
  ChevronDown,
  ChevronRight,
  CircleAlert,
  CircleHelp,
  Clock3,
  Copy,
  Cpu,
  Database,
  DoorOpen,
  Download,
  Ellipsis,
  Filter,
  Folder,
  LoaderCircle,
  LockKeyhole,
  LockKeyholeOpen,
  Moon,
  Network,
  Pencil,
  Plug,
  Plus,
  RefreshCw,
  Search,
  Server,
  ShieldCheck,
  Sun,
  Trash2,
  Unplug,
  Users,
  X,
} from 'lucide-react'
import {
  ROOT,
  CL,
  IB,
  PF,
  CT,
  SESSION,
  CON,
  clients,
  call,
  cancel,
  children,
  clusterNode,
  display,
  expandable,
  folderKey,
  nodeKey,
  message,
  ticket,
  type Grid,
  type Node,
  type Data,
  type Bookmark,
  type Client,
  type Connection,
  type Row,
  type Rule,
  type Startup,
} from './api'
import { Ask, Dialog, ProfileImport, PropertiesForm, ServerForm } from './Forms'
import { Columns, Preferences, SessionForm, Tools, nextRun, type Schedule } from './Tools'
import mark from '../../docs/brand/kraska-logo.svg'
type Modal = {
  kind: string
  server?: Bookmark
  row?: Row
  context?: Data
  title?: string
  body?: string
  action?: () => Promise<void>
}
const emptyGrid: Grid = { order: [], hidden: [], widths: {}, stretch: [], sort: '' }
const labelMap: Row = {
  name: 'Имя',
  address: 'Адрес',
  platform: 'Платформа',
  state: 'Состояние',
  mode: 'Подключение',
  object: 'Потребитель',
  server: 'Сервер',
  cluster: 'Кластер',
  infobase: 'База',
  manager: 'Менеджер',
  service: 'Сервис',
}
const preferred: Record<string, string[]> = {
  [CL]: ['name', 'host', 'port'],
  [IB]: ['name', 'descr', 'dbms', 'db-server', 'db-name'],
  [SESSION]: ['session-id', 'user-name', 'app-id', 'infobase', 'host', 'started-at', 'last-active-at'],
  [CON]: ['conn-id', 'app-id', 'host', 'infobase'],
  [PF]: ['name', 'descr'],
  [CT]: ['name', 'descr', 'group', 'filter'],
  ['server list']: ['name', 'agent-host', 'agent-port', 'port-range'],
}
const commandIcon = (s: string) =>
  s === IB ? (
    <Database className="ib-icon" />
  ) : s === CL ? (
    <Network />
  ) : s === CT || s === 'limit list' ? (
    <ChartColumn />
  ) : s === 'server list' ? (
    <Server />
  ) : s.includes('admin') || s === SESSION || s === CON ? (
    <Users />
  ) : s.includes('profile') || s.startsWith('lock') ? (
    <ShieldCheck className="security-icon" />
  ) : s.startsWith('manager') || s.startsWith('process') ? (
    <Cpu />
  ) : (
    <Folder />
  )
const blank = {
  connections: [],
  labels: {},
  sections: [],
  grids: {},
  warnings: [],
  treeWidth: 320,
  theme: 'Dark',
  autoRefreshSeconds: 0,
  variables: {},
  rasServiceName: '',
  updateRepository: '',
  selectedConnectionId: '',
  windows: false,
} as Startup
const criteriaKey = (n: Node) => n.id + '|' + n.ctx.cluster + '|' + n.ctx.infobase
const ord = new Intl.Collator('ru', { numeric: true, sensitivity: 'base' })
const batchText = (data: Row[]) =>
  data.map((r) => [r.outcome, r.name || r.key, r.message].filter(Boolean).join(' · ')).join('\n') ||
  'Подходящих записей нет.'

export default function App() {
  const [env, setEnv] = useState<Startup>(blank),
    [tools, setTools] = useState<Client[]>([])
  const [sessions, setSessions] = useState<Record<string, Connection>>({})
  const [connecting, pending] = useState<Record<string, number>>({})
  const [tree, setTree] = useState<Record<string, boolean>>({ root: true }),
    [lists, setLists] = useState<Record<string, Row[]>>({})
  const [marks, setMarks] = useState<Record<string, { state: string; title: string }>>({})
  const [exportNotice, setExportNotice] = useState('')
  const [node, view] = useState<Node>(ROOT),
    [selected, select] = useState<Row[]>([])
  const [filter, search] = useState(''),
    [error, fail] = useState(''),
    [status, info] = useState('Загрузка настроек…')
  const [ready, loaded] = useState(false),
    [modal, open] = useState<Modal>(),
    [busy, wait] = useState(0)
  const [menu, pop] = useState<{ x: number; y: number }>(),
    [rowMenu, contextMenu] = useState(false)
  const [filters, setFilters] = useState<Record<string, Rule | undefined>>({})
  const [schedule, plan] = useState<Schedule>(),
    [running, doing] = useState(false)
  const readJob = useRef(0),
    editing = useRef(''),
    dispatched = useRef(0)
  const searchBox = useRef<HTMLInputElement>(null)
  const descriptions = Object.fromEntries(env.sections.map((s) => [s.listCommand, s]))
  const sec = descriptions[node.section],
    active = sessions[node.id],
    server = env.connections.find((s) => s.id === node.id)
  const supports = (command?: string | null) => !!command && !!active?.commands.includes(command)
  const lookup = (r: Node) => children(r, env.sections, sessions[r.id]?.commands || [])
  const childrenHere = lookup(node)
  const isRoot = !node.id,
    isServer = !node.section
  const counter = !!node.row && node.section === CT && supports('counter values')
  const tableSection = counter ? 'counter values' : node.section
  const subdirs = !!node.row && childrenHere.length > 0
  const common = (n: Node) => ({
    id: n.id,
    generation: sessions[n.id]?.generation,
    ctx: n.ctx,
    section: n.section,
  })
  const request = common(node)
  const target = node.row || selected[0]
  const selectedServer = server || env.connections.find((s) => s.id === selected[0]?.$id)
  const contextCluster = node.row && node.section === CL ? node.row.cluster : node.ctx.cluster
  const inProfile = node.section === PF || !!node.ctx.profile
  const profileName = node.ctx.profile || target?.name || ''
  const criteria = filters[criteriaKey(node)]
  const tableId = counter ? nodeKey(node) : folderKey(node)
  const settingsKey = isRoot ? 'servers' : subdirs ? 'folders' : tableSection || 'server'
  const grid = env.grids[settingsKey] || emptyGrid
  const title = isRoot
    ? 'Центральные серверы 1С'
    : node.row
      ? display(node.row, sec)
      : sec?.title || server?.name || 'Сервер'
  const rootRows = env.connections.map(
    (b) =>
      ({
        $id: b.id,
        name: b.name,
        address: b.settings.useWindowsAuthentication ? b.settings.agentEndpoint : b.settings.endpoint,
        mode: b.settings.useWindowsAuthentication ? 'Windows / COM' : 'RAS',
        platform: tools.find((t) => t.path === b.settings.racPath)?.version || '—',
        state: connecting[b.id] ? 'Подключение…' : sessions[b.id] ? 'Подключён' : 'Не подключён',
      }) as Row,
  )
  const rows: Row[] = isRoot
    ? rootRows
    : subdirs || !sec
      ? childrenHere.map((s) => ({ $section: s.section, name: descriptions[s.section].title }))
      : node.row && !counter
        ? [node.row]
        : lists[tableId] || []
  const label = (field: string) => env.labels[field] || labelMap[field] || field
  const keys = new Set(rows.flatMap((r) => Object.keys(r).filter((k) => !k.startsWith('$'))))
  const allFields = [
    ...new Set([...grid.order, ...(preferred[tableSection] || ['name', 'descr', 'object']), ...keys]),
  ].filter((k) => keys.has(k))
  const shown = allFields.filter((k) => !grid.hidden.includes(k))
  const fields = shown.length ? shown : allFields
  const sort = grid.sort?.replace(/^-/, '') || ''
  const query = filter.trim().toLowerCase()
  const visible = rows.filter((r) => !query || fields.some((k) => (r[k] || '').toLowerCase().includes(query)))
  if (sort)
    visible.sort((a, b) => (grid.sort.startsWith('-') ? -1 : 1) * ord.compare(a[sort] || '', b[sort] || ''))
  const selectedKey = isRoot ? '$id' : subdirs || isServer ? '$section' : counter ? 'object' : sec?.key
  const selectedRows = visible.filter((r) => selected.some((v) => same(v, r)))
  function same(a: Row, b: Row) {
    return a === b || (!!a[selectedKey] && a[selectedKey] === b[selectedKey])
  }
  const errorOf = (e: unknown) => {
    if (!message(e).includes('Выбор файла отменён')) fail(message(e))
  }
  const notify = (s: string) => {
    info(s)
    fail('')
  }
  function abortRead() {
    if (readJob.current) {
      void cancel(readJob.current).catch(() => {})
      readJob.current = 0
      wait(0)
    }
  }
  async function startup() {
    try {
      const e = await call<Startup>('startup')
      setTools(await clients())
      setEnv(e)
      loaded(true)
      info('Серверов · ' + e.connections.length)
      fail(e.warnings.join(' · '))
      const saved = e.connections.find((b) => b.id === e.selectedConnectionId)
      if (saved) select([{ $id: saved.id }])
    } catch (e) {
      errorOf(e)
      info('Не удалось загрузить настройки')
    }
  }
  useEffect(() => {
    void startup()
  }, [])
  function savePrefs(data: Data) {
    return call('preferences', data).then(() => {
      setEnv((e) => ({
        ...e,
        ...data,
        autoRefreshSeconds: Number(data.seconds ?? e.autoRefreshSeconds),
        treeWidth: Number(data.width ?? e.treeWidth),
        rasServiceName: String(data.service ?? e.rasServiceName),
        updateRepository: String(data.repository ?? e.updateRepository),
      }))
    })
  }
  function setGrid(g: Grid) {
    setEnv((e) => ({ ...e, grids: { ...e.grids, [settingsKey]: g } }))
    call('preferences', { section: settingsKey, grid: g }).catch(errorOf)
  }
  const showGrid = (sort: string) => setGrid({ ...grid, sort })
  const addressOf = (b: Bookmark) =>
    b.settings.useWindowsAuthentication ? b.settings.agentEndpoint : b.settings.endpoint
  function reset(id: string) {
    setLists((old) => Object.fromEntries(Object.entries(old).filter(([k]) => !k.startsWith('["' + id + '"'))))
    setMarks((old) => Object.fromEntries(Object.entries(old).filter(([k]) => !k.startsWith('["' + id + '"'))))
    setTree((t) => Object.fromEntries(Object.entries(t).filter(([k]) => !k.startsWith('["' + id + '"'))))
    if (schedule?.target.id === id) plan(undefined)
  }
  function begin(b: Bookmark) {
    const cfg = b.settings
    if (
      !cfg.useWindowsAuthentication &&
      ((cfg.agentUser && !cfg.agentKey && !b.agentStored) ||
        (cfg.clusterUser && !cfg.clusterKey && !b.clusterStored))
    ) {
      manage(b)
      return
    }
    void connect(b)
  }
  async function connect(b: Bookmark, editor = false) {
    const req = ticket(),
      id = b.id
    if (connecting[id]) return
    if (editor) editing.current = id
    pending((old) => ({ ...old, [id]: req }))
    notify('Подключение · ' + b.name)
    const stamp = ++dispatched.current
    try {
      const live = await call<Connection>('connect', { id }, req)
      reset(id)
      setSessions((old) => ({ ...old, [id]: live }))
      const n = clusterNode(id)
      setLists((old) => ({ ...old, [folderKey(n)]: live.rows }))
      setTree((old) => ({ ...old, root: true, [nodeKey({ ...ROOT, id })]: true, [nodeKey(n)]: true }))
      if (stamp === dispatched.current) {
        abortRead()
        view(n)
        select([])
        search('')
      }
      notify('Подключено · ' + b.name + ' · ' + live.version)
      if (live.notice) fail(live.notice)
    } catch (e) {
      fail(b.name + ' · ' + message(e))
      if (editor) throw e
    } finally {
      pending((old) => {
        const next = { ...old }
        delete next[id]
        return next
      })
      if (editing.current === id) editing.current = ''
    }
  }
  async function saveServer(data: Data, start: boolean) {
    const server = await call<Bookmark>('saveServer', data)
    setEnv((e) => ({
      ...e,
      connections: e.connections.some((s) => s.id === server.id)
        ? e.connections.map((s) => (s.id === server.id ? server : s))
        : [...e.connections, server],
    }))
    if (start)
      await connect(server, true).catch((e) => {
        throw Object.assign(new Error(message(e)), { server })
      })
    else notify('Сохранено · ' + server.name)
    return server
  }
  async function disconnect(b: Bookmark, remove = false) {
    await call(remove ? 'removeServer' : 'disconnect', { id: b.id })
    if (node.id === b.id) navigate(ROOT)
    reset(b.id)
    setSessions((old) => {
      const m = { ...old }
      delete m[b.id]
      return m
    })
    if (remove) setEnv((e) => ({ ...e, connections: e.connections.filter((s) => s.id !== b.id) }))
    select([])
    notify((remove ? 'Удалён · ' : 'Отключён · ') + b.name)
  }
  async function load(n: Node, rule?: Rule, updatedBase?: Row) {
    abortRead()
    if (!n.section || !sessions[n.id]) return
    const cmd = n.section
    const values = cmd === CT && n.row && sessions[n.id].commands.includes('counter values')
    const locks = cmd === IB && n.row
    if (n.row && !values && !locks) return
    const req = ticket()
    readJob.current = req
    wait(req)
    const key = values ? nodeKey(n) : folderKey(n)
    const invalidate = (row: Row) =>
      setMarks((t) => {
        const next = { ...t }
        delete next[nodeKey({ ...n, row })]
        return next
      })
    const readMark = async (row: Row) => {
      const mark = await call<{ state: string; title: string }>('restrictions', { ...common(n), row }, req)
      if (req === readJob.current) setMarks((t) => ({ ...t, [nodeKey({ ...n, row })]: mark }))
    }
    try {
      if (locks) {
        invalidate(locks)
        await readMark(locks)
      } else {
        if (updatedBase) invalidate(updatedBase)
        const data = await call<Row[]>(
          'list',
          {
            ...common(n),
            section: values ? 'counter values' : cmd,
            counter: values ? n.row?.name : undefined,
            criteria: cmd === SESSION ? rule : undefined,
          },
          req,
        )
        if (req !== readJob.current) return
        setLists((st) => ({ ...st, [key]: data }))
        const field = values ? 'object' : descriptions[cmd]?.key
        select((previous) => {
          const keys = new Set(previous.map((row) => row[field]).filter(Boolean))
          return data.filter((r) => keys.has(r[field]))
        })
        notify('Прочитано объектов · ' + data.length + ' · ' + new Date().toLocaleTimeString())
        if (updatedBase) {
          const current = data.find((r) => r.infobase === updatedBase.infobase)
          if (current) await readMark(current)
        }
      }
    } catch (e) {
      if (req === readJob.current) errorOf(e)
    } finally {
      if (req === readJob.current) {
        readJob.current = 0
        wait(0)
      }
    }
  }
  function navigate(n: Node, updatedBase?: Row) {
    setExportNotice('')
    dispatched.current++
    view(n)
    select([])
    search('')
    fail('')
    pop(undefined)
    setTree((t) => ({ ...t, [nodeKey(n)]: true }))
    void load(n, filters[criteriaKey(n)], updatedBase)
  }
  function refresh() {
    if (isRoot) {
      notify('Серверов · ' + env.connections.length)
      return
    }
    if (node.row && !counter && node.section !== IB) {
      navigate({ ...node, row: undefined })
      return
    }
    void load(node, criteria)
  }
  function done(msg: string) {
    open(undefined)
    notify(msg)
    const updatedBase = node.section === IB && modal?.kind === 'properties' ? modal.row : undefined
    navigate({ ...node, row: undefined }, updatedBase)
  }
  const ask = (title: string, body: string, action: () => Promise<void>) =>
    open({ kind: 'ask', title, body, action })
  const show = (title: string, body: string) => open({ kind: 'result', title, body })
  const manage = (server?: Bookmark, copy = false) => open({ kind: copy ? 'copy' : 'server', server })
  function properties(row?: Row) {
    if (isServer) return manage(selectedServer)
    if (row || supports(sec?.createCommand))
      open({
        kind: 'properties',
        row,
        context: request,
        title: row ? 'Свойства · ' + display(row, sec) : 'Создать · ' + sec.title,
      })
  }
  const remove = () => {
    if (isServer && selectedServer) {
      ask(
        'Удалить сервер',
        selectedServer.name + ' будет удалён из списка подключений. Сам сервер останется доступен.',
        async () => {
          await disconnect(selectedServer, true)
          open(undefined)
        },
      )
      return
    }
    if (!target || !sec) return
    const batch = node.section === SESSION || node.section === CON
    const action = batch
      ? node.section === SESSION
        ? 'Завершить сеансы'
        : 'Отключить соединения'
      : node.section === IB
        ? 'Снять регистрацию'
        : 'Удалить объект'
    ask(
      action,
      batch
        ? 'Выбрано строк · ' +
            selectedRows.length +
            '\n' +
            selectedRows
              .slice(0, 12)
              .map((row) => [row['user-name'], row['app-id'], row[selectedKey]].filter(Boolean).join(' · '))
              .join('\n') +
            (selectedRows.length > 12 ? '\n…' : '')
        : display(target, sec) + (node.section === IB ? '\nДанные СУБД сохранятся.' : ''),
      async () => {
        if (batch) {
          const out = await call<Row[]>('batch', { ...request, rows: selectedRows })
          refresh()
          show('Результат операции', batchText(out))
        } else {
          await call('delete', { ...request, row: target })
          done('Объект удалён.')
        }
      },
    )
  }
  const close = () => open(undefined)
  const enabled = !!active && !busy
  const editable = isServer ? !!selectedServer : enabled && !!target
  const deletable = isServer
    ? !!selectedServer && !connecting[selectedServer.id]
    : enabled && !!target && supports(sec.deleteCommand)
  const creatable = isServer || (enabled && supports(sec.createCommand))
  const add = () => (isServer ? manage() : properties())
  const copyable = selectedRows[0]
  const act = (fn: () => void) => {
    pop(undefined)
    fn()
  }
  const copyText = (s: string) =>
    navigator.clipboard
      .writeText(s)
      .then(() => notify('Скопировано.'))
      .catch(errorOf)
  async function scheduleJob(criteria: Rule, dry: boolean, seconds: number, daily: string) {
    const target = { ...request, section: SESSION, ctx: { cluster: contextCluster } }
    if (seconds || daily) {
      if (
        JSON.stringify(criteria) ===
        JSON.stringify({
          base: '',
          user: '',
          app: '',
          state: 'all',
          minCurrentCallSeconds: 0,
          minSleepMinutes: 0,
          excludedUsers: '',
          excludedApps: '',
          excludedBases: '',
        })
      )
        throw Error('Задайте условия очистки.')
      plan({ target, criteria, dry, seconds, daily, next: nextRun(seconds, daily) })
      notify('Расписание включено · ' + active.endpoint)
      close()
      return Promise.resolve()
    }
    return call<Row[]>('cleanup', { ...target, criteria, dry }).then((data) => {
      show('Результат очистки', batchText(data))
      refresh()
    })
  }
  useEffect(() => {
    if (modal || running || !ready || busy) return
    if (schedule) {
      const id = setTimeout(
        () => {
          doing(true)
          call<Row[]>('cleanup', { ...schedule.target, criteria: schedule.criteria, dry: schedule.dry })
            .then((r) => {
              if (r.some((x) => ['Ошибка', 'Неопределённо'].includes(x.outcome))) throw Error(batchText(r))
              notify('Очистка · обработано ' + r.length)
              plan((current) =>
                current === schedule
                  ? { ...schedule, next: nextRun(schedule.seconds, schedule.daily) }
                  : current,
              )
            })
            .catch((e) => {
              plan(undefined)
              errorOf(e)
            })
            .finally(() => doing(false))
        },
        Math.max(0, schedule.next - Date.now()),
      )
      return () => clearTimeout(id)
    }
  }, [schedule, modal, running, ready, busy])
  useEffect(() => {
    if (!env.autoRefreshSeconds || modal || busy || running || !node.section || (node.row && !counter)) return
    const id = setInterval(() => void load(node, criteria), env.autoRefreshSeconds * 1000)
    return () => clearInterval(id)
  }, [node, env.autoRefreshSeconds, modal, busy, criteria, running, active])
  useEffect(() => {
    function key(e: KeyboardEvent) {
      if (modal || !ready) return
      if (e.key === 'Escape') {
        pop(undefined)
        abortRead()
      }
      if (e.key === 'F5') {
        e.preventDefault()
        refresh()
      }
      if (e.ctrlKey && e.key === 'f') {
        e.preventDefault()
        searchBox.current?.focus()
      }
      if (e.target instanceof HTMLInputElement) return
      if (e.key === 'Insert' && creatable) add()
      if (e.key === 'Delete' && deletable) remove()
      if (e.key === 'F2' && editable) properties(target)
    }
    window.addEventListener('keydown', key)
    return () => window.removeEventListener('keydown', key)
  })
  function menuAt(x: number, y: number, context = false) {
    contextMenu(context)
    pop({ x: Math.min(x, window.innerWidth - 264), y: Math.min(y, window.innerHeight - 365) })
  }
  function onRow(r: Row) {
    if (isRoot) {
      const b = env.connections.find((b) => b.id === r.$id)!
      if (sessions[b.id]) navigate(clusterNode(b.id))
      else begin(b)
    } else if (r.$section) navigate(childrenHere.find((n) => n.section === r.$section)!)
    else if (!counter && expandable.includes(node.section) && !node.row) navigate({ ...node, row: r })
    else properties(counter ? node.row : r)
  }
  function treeKeys(e: React.KeyboardEvent<HTMLElement>) {
    const key = e.key
    if (!['ArrowDown', 'ArrowUp', 'ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(key)) return
    if (!(e.target instanceof HTMLElement)) return
    const current = e.target.closest('.branch')
    if (!current) return
    const nodes = Array.from(e.currentTarget.querySelectorAll<HTMLElement>('.branch'))
    const ix = nodes.findIndex((el) => el === current),
      caret = current.querySelector<HTMLElement>('.caret')
    const left = key === 'ArrowLeft',
      right = key === 'ArrowRight'
    e.preventDefault()
    if (caret && ((left && caret.ariaExpanded === 'true') || (right && caret.ariaExpanded === 'false'))) {
      caret.click()
      return
    }
    const parent =
      ix === 0
        ? current
        : current.parentElement?.parentElement?.closest('section')?.querySelector('.branch') || nodes[0]
    const dest = left
      ? parent
      : right && !caret
        ? current
        : nodes[key === 'Home' ? 0 : key === 'End' ? nodes.length - 1 : key === 'ArrowUp' ? ix - 1 : ix + 1]
    const button = dest?.querySelector<HTMLElement>('.node')
    if (button && dest !== current) {
      button.focus()
      button.click()
    }
  }
  function nodeView(n: Node, level = 0): ReactNode {
    const k = nodeKey(n),
      folder = descriptions[n.section],
      s = env.connections.find((b) => b.id === n.id)
    const quick = lookup(n)
    const isFolder = n.section && !n.row && expandable.includes(n.section)
    const has = !!quick.length || isFolder
    const on = !!tree[k],
      caption = n.row ? display(n.row, folder) : folder?.title || s?.name || ''
    const mark = n.section === IB && n.row ? marks[k] : undefined
    const Badge =
      (
        { All: LockKeyhole, Free: LockKeyholeOpen, Jobs: Clock3, Sessions: DoorOpen } as Record<
          string,
          typeof LockKeyhole
        >
      )[mark?.state || ''] || CircleHelp
    return (
      <section key={k}>
        <div className="branch" style={{ paddingLeft: level * 15 }}>
          {has ? (
            <button
              className="caret"
              aria-expanded={on}
              title={on ? 'Свернуть' : 'Развернуть'}
              onClick={() => {
                if (!on && isFolder && !lists[folderKey(n)]) navigate(n)
                else setTree({ ...tree, [k]: !on })
              }}
            >
              {on ? <ChevronDown /> : <ChevronRight />}
            </button>
          ) : (
            <i />
          )}
          <button
            className="node"
            aria-current={nodeKey(node) === k}
            title={caption}
            onClick={() => navigate(n)}
            onDoubleClick={() => {
              if (!n.section && s && !sessions[s.id]) begin(s)
              else if (n.row) properties(n.row)
            }}
            onContextMenu={(e) => {
              e.preventDefault()
              navigate(n)
              menuAt(e.clientX, e.clientY, true)
            }}
          >
            {!n.section ? <Server /> : commandIcon(n.section)}
            <span>{caption}</span>
            {!n.section &&
              (connecting[n.id] ? (
                <LoaderCircle className="spin end" />
              ) : (
                <i className={'dot end ' + (sessions[n.id] ? 'green' : '')} />
              ))}
            {n.section === IB && n.row && (
              <i
                className={'badge ' + (mark?.state || 'Unknown')}
                title={mark?.title || 'Состояние ограничений неизвестно'}
              >
                <Badge />
              </i>
            )}
          </button>
        </div>
        {on && quick.map((child) => nodeView(child, level + 1))}
        {on && isFolder && (lists[folderKey(n)] || []).map((row) => nodeView({ ...n, row }, level + 1))}
      </section>
    )
  }
  const widthOf = (field: string) =>
    grid.widths[field] ||
    ({ name: 245, descr: 200, address: 185, object: 285, host: 165, port: 85 } as Record<string, number>)[
      field
    ] ||
    155
  const icons = (title: string, icon: ReactNode, fn: () => void, ok = true) => (
    <button className="icon" title={title} aria-label={title} onClick={fn} disabled={!ok || !ready}>
      {icon}
    </button>
  )
  const item = (text: string, fn: () => void, ok = true) => (
    <button key={text} disabled={!ok} onClick={() => act(fn)}>
      {text}
    </button>
  )
  const connected = !!(selectedServer && sessions[selectedServer.id])
  const connectingId = selectedServer?.id || ''
  const job = connecting[connectingId]
  const toggleConnection = () => {
    if (!selectedServer) return
    if (job) {
      cancel(job).catch(errorOf)
      return
    }
    if (connected) void disconnect(selectedServer).catch(errorOf)
    else begin(selectedServer)
  }
  const toolbar = (
    <>
      {icons(isServer ? 'Добавить сервер' : 'Создать', <Plus />, add, creatable)}
      {isServer && icons('Копировать сервер', <Copy />, () => manage(selectedServer, true), !!selectedServer)}
      {isServer &&
        icons(
          job ? 'Отменить' : connected ? 'Отключить' : 'Подключить',
          job ? <X /> : connected ? <Unplug /> : <Plug />,
          toggleConnection,
          !!selectedServer,
        )}
      {icons(isServer ? 'Настройки сервера' : 'Свойства', <Pencil />, () => properties(target), editable)}
      {icons(
        node.section === SESSION
          ? 'Завершить сеансы'
          : node.section === CON
            ? 'Отключить соединения'
            : 'Удалить',
        <Trash2 />,
        remove,
        deletable,
      )}
      {icons(busy ? 'Отменить чтение' : 'Обновить', busy ? <X /> : <RefreshCw />, busy ? abortRead : refresh)}
      {icons(
        'Отбор сеансов',
        <Filter />,
        () => open({ kind: 'filter' }),
        enabled && node.section === SESSION,
      )}
      {icons('Другие действия', <Ellipsis />, () => menuAt(window.innerWidth - 275, 64))}
    </>
  )
  const extra = (
    <>
      {rowMenu && (
        <>
          {item(isServer ? 'Добавить сервер' : 'Создать', add, creatable)}
          {item(isServer ? 'Настройки сервера' : 'Свойства', () => properties(target), editable)}
          {item('Удалить', remove, deletable)}
          {item('Обновить', refresh)}
        </>
      )}
      {isServer && selectedServer && (
        <>
          {item(connected ? 'Отключить' : 'Подключить', toggleConnection)}
          {connected && item('Переподключить', () => begin(selectedServer))}
          {item('Копировать сервер', () => manage(selectedServer, true))}
        </>
      )}
      {inProfile && active && !active.windows && (
        <>
          {item(
            'Сохранить профиль в JSON…',
            () =>
              void call<{ warning?: string }>('profileExport', {
                ...request,
                section: PF,
                row: { name: profileName },
              })
                .then(({ warning }) => {
                  notify('Профиль «' + profileName + '» сохранён.')
                  setExportNotice(
                    warning ? 'Профиль «' + profileName + '» сохранён без пересчёта хешей.\n' + warning : '',
                  )
                })
                .catch(errorOf),
            !!profileName,
          )}
          {item('Загрузить профиль из JSON…', () => open({ kind: 'import' }), supports('profile update'))}
        </>
      )}
      {['rule', 'service-setting'].includes(sec?.mode) &&
        supports(sec.mode + ' apply') &&
        item('Применить изменения', () =>
          ask('Применить изменения', sec.title + ' · ' + active.endpoint, async () => {
            await call('apply', request)
            done('Изменения применены.')
          }),
        )}
      {contextCluster &&
        supports('infobase create') &&
        !active.windows &&
        item('Создать базу СУБД…', () =>
          open({
            kind: 'physical',
            context: { ...request, section: IB, ctx: { cluster: contextCluster } },
            title: 'Создать физическую базу и зарегистрировать ИБ',
          }),
        )}
      {contextCluster &&
        supports('session terminate') &&
        item('Очистка сеансов…', () => open({ kind: 'cleanup' }))}
      {schedule &&
        item('Остановить расписание', () => {
          plan(undefined)
          notify('Расписание остановлено.')
        })}
      {active &&
        !active.windows &&
        item('Команды RAC…', () =>
          open({
            kind: 'manual',
            context: {
              ...request,
              section: node.section || CL,
              ctx: { ...node.ctx, cluster: contextCluster },
            },
            title: 'Команды RAC',
          }),
        )}
      <hr />
      {item(
        counter ? 'Копировать потребителя' : 'Копировать идентификатор',
        () => void copyText(copyable[selectedKey] || ''),
        !!copyable?.[selectedKey],
      )}
      {item('Копировать строку JSON', () => void copyText(JSON.stringify(copyable, null, 2)), !!copyable)}
      {item('Колонки…', () => open({ kind: 'columns' }), !!fields.length)}
      {item('Экспорт списка…', () => open({ kind: 'export' }), visible.length > 0)}
      <hr />
      {(node.section === SESSION || node.section === CON) &&
        item(
          'Проверить выбранные записи…',
          () =>
            void call<Row[]>('batch', { ...request, rows: selectedRows, dry: true })
              .then((data) => show('Проверка без изменений', batchText(data)))
              .catch(errorOf),
          !!selectedRows.length,
        )}
      {item('Журнал операций…', () => open({ kind: 'journal' }))}
      {env.windows && item('Служба RAS…', () => open({ kind: 'service' }))}
      {item('Возможности подключения…', () => {
        if (!active)
          show(
            'Возможности подключения',
            'Выберите RAC и подключитесь к RAS для просмотра команд и параметров.',
          )
        else
          void call<string>('capabilities', { ...request, section: CL })
            .then((text) => show('Возможности подключения', text))
            .catch(errorOf)
      })}
      {item('Параметры…', () => open({ kind: 'prefs' }))}
      {item('Проверить обновления…', () => open({ kind: 'updates' }))}
    </>
  )
  function dialog(m: Modal) {
    const base = { close, notify }
    switch (m.kind) {
      case 'server':
      case 'copy':
        return (
          <ServerForm
            {...base}
            bookmark={m.server}
            copy={m.kind === 'copy'}
            tools={tools}
            addTool={(t) => setTools((list) => (list.some((x) => x.id === t.id) ? list : [...list, t]))}
            windows={env.windows}
            save={saveServer}
            connecting={!!connecting[m.server?.id || '']}
            abort={(id) => {
              const job = connecting[id || editing.current]
              if (job) cancel(job).catch(errorOf)
            }}
          />
        )
      case 'properties':
      case 'manual':
      case 'physical':
        return (
          <PropertiesForm
            {...base}
            context={m.context!}
            initial={m.row}
            commands={active.commands}
            title={m.title!}
            physical={m.kind === 'physical'}
            manual={m.kind === 'manual'}
            done={done}
          />
        )
      case 'import':
        return <ProfileImport {...base} initial={profileName} context={request} done={done} />
      case 'ask':
        return <Ask action="Подтвердить" title={m.title!} text={m.body!} run={m.action!} close={close} />
      case 'prefs':
        return <Preferences {...base} initial={env} apply={savePrefs} />
      case 'service':
      case 'updates':
      case 'journal':
        return <Tools {...base} initial={env} kind={m.kind} apply={savePrefs} />
      case 'columns':
        return (
          <Columns
            {...base}
            fields={allFields}
            grid={grid}
            label={label}
            save={(g) => {
              setGrid(g)
              close()
            }}
          />
        )
      case 'cleanup':
      case 'filter':
        return (
          <SessionForm
            {...base}
            run={scheduleJob}
            cleanup={m.kind === 'cleanup'}
            criteria={m.kind === 'filter' ? criteria : undefined}
            change={(r) => {
              setFilters({ ...filters, [criteriaKey(node)]: r })
              close()
              void load(node, r)
            }}
          />
        )
      case 'export':
        return (
          <Dialog compact title="Экспорт таблицы" close={close}>
            {[
              ['Все строки с учётом отбора', visible],
              ['Выбранные строки', selectedRows],
            ].map(([name, data]) => (
              <section key={String(name)}>
                <strong>
                  {String(name)} · {data.length}
                </strong>
                <div className="row">
                  {['csv', 'xlsx', 'json', 'jsonl'].map((format) => (
                    <button
                      key={format}
                      disabled={!data.length}
                      onClick={() => {
                        void call('export', { fields, rows: data, format })
                          .then(() => notify('Таблица сохранена.'))
                          .catch(errorOf)
                        close()
                      }}
                    >
                      <Download />
                      {format.toUpperCase()}
                    </button>
                  ))}
                </div>
              </section>
            ))}
          </Dialog>
        )
      default:
        return (
          <Dialog compact title={m.title || 'Результат'} close={close}>
            <pre>{m.body}</pre>
          </Dialog>
        )
    }
  }
  function drag(
    e: MouseEvent,
    initial: number,
    adjust: (n: number) => void,
    save: (n: number) => void,
    min: number,
    max: number,
  ) {
    e.preventDefault()
    e.stopPropagation()
    const start = e.clientX
    let size = initial
    function move(e: globalThis.MouseEvent) {
      size = Math.max(min, Math.min(max, initial + e.clientX - start))
      adjust(size)
    }
    function finish() {
      document.removeEventListener('mousemove', move)
      document.removeEventListener('mouseup', finish)
      save(size)
    }
    document.addEventListener('mousemove', move)
    document.addEventListener('mouseup', finish)
  }
  const dark = env.theme === 'Dark'
  const [top, scroll] = useState(0)
  const scroller = useRef<HTMLDivElement>(null)
  useEffect(() => {
    scroll(0)
    if (scroller.current) scroller.current.scrollTop = 0
  }, [tableId, filter, grid.sort])
  const first =
    visible.length > 160 ? Math.max(0, Math.min(visible.length - 1, Math.floor(top / 31) - 10)) : 0
  const end =
    visible.length > 160
      ? Math.min(first + Math.ceil(window.innerHeight / 31) + 22, visible.length)
      : visible.length
  const [lastCell, cell] = useState('')
  const anchor = useRef(0)
  function selectRow(e: MouseEvent, r: Row, index: number) {
    const el = (e.target as HTMLElement).closest('td')
    cell(el?.textContent || '')
    if (e.shiftKey)
      select(visible.slice(Math.min(anchor.current, index), Math.max(anchor.current, index) + 1))
    else {
      anchor.current = index
      if (e.ctrlKey || e.metaKey)
        select(
          selectedRows.some((x) => same(x, r))
            ? selectedRows.filter((x) => !same(x, r))
            : [...selectedRows, r],
        )
      else select([r])
    }
  }
  return (
    <div
      data-theme={dark ? 'dark' : 'light'}
      className="shell"
      style={{ gridTemplateColumns: 'clamp(207px,' + env.treeWidth + 'px,38vw) 5px minmax(0,1fr)' }}
    >
      <aside>
        <div className="brand">
          <img src={mark} width="19" alt="" />
          kRASka
          <button
            className="icon end"
            title="Сменить тему"
            onClick={() => savePrefs({ theme: dark ? 'Light' : 'Dark' }).catch(errorOf)}
          >
            {dark ? <Moon /> : <Sun />}
          </button>
        </div>
        <div className="navtitle">
          Серверы 1С<div className="end">{icons('Новый сервер', <Plus />, () => manage())}</div>
        </div>
        <nav onKeyDown={treeKeys} aria-label="Серверы 1С">
          <div className="branch">
            <button
              className="caret"
              aria-expanded={tree.root}
              title="Список серверов"
              onClick={() => setTree({ ...tree, root: !tree.root })}
            >
              {tree.root ? <ChevronDown /> : <ChevronRight />}
            </button>
            <button
              className="node"
              aria-current={isRoot}
              onClick={() => navigate(ROOT)}
              onContextMenu={(e) => {
                e.preventDefault()
                navigate(ROOT)
                menuAt(e.clientX, e.clientY, true)
              }}
            >
              <Server />
              <span>Центральные серверы 1С</span>
            </button>
          </div>
          {tree.root && env.connections.map((b) => nodeView({ ...ROOT, id: b.id }, 1))}
        </nav>
      </aside>
      <div
        className="split"
        role="separator"
        aria-label="Ширина дерева"
        onMouseDown={(e) =>
          drag(
            e,
            env.treeWidth,
            (w) => setEnv((old) => ({ ...old, treeWidth: w })),
            (width) => savePrefs({ width }).catch(errorOf),
            208,
            Math.round(window.innerWidth * 0.38),
          )
        }
      />
      <main>
        <header className="toolbar">
          <h1 title={title}>{title}</h1>
          <div className="actions">
            <small>{visible.length}</small>
            {toolbar}
            <label className="search">
              <Search />
              <input
                ref={searchBox}
                aria-label="Поиск"
                placeholder="Найти…"
                value={filter}
                onChange={(e) => {
                  search(e.target.value)
                  select([])
                }}
                type="search"
              />
            </label>
          </div>
        </header>
        {exportNotice && (
          <div className="export-notice" role="status">
            <span>{exportNotice}</span>
            <button className="icon end" title="Скрыть сведения о хешах" onClick={() => setExportNotice('')}>
              <X />
            </button>
          </div>
        )}
        {error && (
          <div role="alert">
            <CircleAlert />
            <span>{error}</span>
            <button className="icon end" title="Закрыть сообщение" onClick={() => fail('')}>
              <X />
            </button>
          </div>
        )}
        {(busy || (!ready && !error)) && (
          <div role="status">
            <LoaderCircle className="spin" />
            Чтение данных…
          </div>
        )}
        {isRoot && !env.connections.length && !error && ready ? (
          <div className="empty">
            <Server />
            <strong>Центральные серверы 1С</strong>
            <p>Добавьте сервер, чтобы открыть его кластеры.</p>
            <button className="primary" onClick={add}>
              <Plus />
              Добавить сервер
            </button>
          </div>
        ) : !active && !isRoot ? (
          <div className="empty">
            <Unplug />
            <strong>{server?.name}</strong>
            <p>{server && addressOf(server)}</p>
            <button className="primary" onClick={toggleConnection}>
              {job ? 'Отменить' : 'Подключить'}
            </button>
          </div>
        ) : (
          <div
            className="grid"
            ref={scroller}
            onScroll={(e) => scroll(e.currentTarget.scrollTop)}
            onContextMenu={(e) => {
              e.preventDefault()
              menuAt(e.clientX, e.clientY, true)
            }}
          >
            <table style={{ minWidth: fields.reduce((n, k) => n + widthOf(k), 0) }}>
              <thead>
                <tr>
                  {fields.map((k) => (
                    <th
                      key={k}
                      style={{ width: grid.stretch.includes(k) ? undefined : widthOf(k) }}
                      title={k}
                    >
                      <button
                        onClick={() => showGrid(sort === k ? (grid.sort.startsWith('-') ? '' : '-' + k) : k)}
                      >
                        {label(k)}
                        {sort === k && (grid.sort.startsWith('-') ? <ArrowDown /> : <ArrowUp />)}
                      </button>
                      <span
                        className="handle"
                        onMouseDown={(e) =>
                          drag(
                            e,
                            e.currentTarget.parentElement!.clientWidth,
                            (n) => {
                              const col = e.target as HTMLElement
                              if (col.parentElement) col.parentElement.style.width = n + 'px'
                            },
                            (w) => setGrid({ ...grid, widths: { ...grid.widths, [k]: w } }),
                            72,
                            1000,
                          )
                        }
                      />
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {first > 0 && <tr style={{ height: first * 31 }} />}
                {visible.slice(first, end).map((r, i) => (
                  <tr
                    key={first + i}
                    data-row={first + i}
                    tabIndex={0}
                    aria-selected={selectedRows.some((x) => same(x, r))}
                    onClick={(e) => selectRow(e, r, first + i)}
                    onDoubleClick={() => onRow(r)}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter') onRow(r)
                      if (['ArrowDown', 'ArrowUp', 'Home', 'End', 'PageUp', 'PageDown'].includes(e.key)) {
                        e.preventDefault()
                        const page = Math.max(1, Math.floor((scroller.current?.clientHeight || 340) / 31) - 1)
                        const delta =
                          e.key === 'PageUp'
                            ? -page
                            : e.key === 'PageDown'
                              ? page
                              : e.key === 'ArrowDown'
                                ? 1
                                : -1
                        const dest =
                          e.key === 'Home'
                            ? 0
                            : e.key === 'End'
                              ? visible.length - 1
                              : Math.max(0, Math.min(visible.length - 1, first + i + delta))
                        if (e.shiftKey)
                          select(
                            visible.slice(Math.min(anchor.current, dest), Math.max(anchor.current, dest) + 1),
                          )
                        else {
                          select([visible[dest]])
                          anchor.current = dest
                        }
                        if (scroller.current && (dest >= end || dest < first))
                          scroller.current.scrollTop = dest * 31
                        requestAnimationFrame(() =>
                          scroller.current?.querySelector<HTMLElement>('[data-row="' + dest + '"]')?.focus(),
                        )
                      }
                      if (e.key === ' ') {
                        e.preventDefault()
                        select([r])
                      }
                    }}
                    onContextMenu={(e) => {
                      if (!selectedRows.some((x) => same(x, r))) select([r])
                      cell((e.target as HTMLElement).textContent || '')
                    }}
                  >
                    {fields.map((k, j) => (
                      <td key={k} title={r[k]}>
                        <span>
                          {!j && commandIcon(r.$section || node.section || 'server list')}
                          {r[k]}
                        </span>
                      </td>
                    ))}
                  </tr>
                ))}
                {end < visible.length && <tr style={{ height: (visible.length - end) * 31 }} />}
              </tbody>
            </table>
            {!visible.length && !busy && (
              <p className="hint">
                {rows.length ? 'Совпадений нет.' : counter ? 'У счётчика нет потребителей.' : 'Нет записей.'}
              </p>
            )}
          </div>
        )}
        <div className="substatus">
          {selectedRows.length
            ? 'Выбрано · ' +
              selectedRows.length +
              '    ' +
              (isRoot ? selectedRows[0].name : selectedRows[0][selectedKey] || '')
            : criteria
              ? 'Включён отбор сеансов'
              : counter
                ? 'Потребители счётчика'
                : 'Объект не выбран'}
        </div>
      </main>
      <footer>
        <i className={'dot ' + (active ? 'green' : '')} />
        <span className={active ? 'green' : ''}>{active?.endpoint || 'Нет подключения'}</span>
        <span>{status}</span>
        {schedule && <span>Очистка · {new Date(schedule.next).toLocaleTimeString()}</span>}
        <span className="end">
          {active
            ? active.windows
              ? 'Windows / COM'
              : 'RAC ' + (tools.find((t) => t.path === active.settings.racPath)?.version || '')
            : 'RAS / COM'}
        </span>
      </footer>
      {menu && (
        <>
          <div className="cover" onMouseDown={() => pop(undefined)} />
          <div className="menu" role="menu" style={{ left: menu.x, top: Math.max(4, menu.y) }}>
            {rowMenu && item('Копировать значение', () => void copyText(lastCell), !!copyable && !!lastCell)}
            {extra}
          </div>
        </>
      )}
      {modal && dialog(modal)}
    </div>
  )
}
