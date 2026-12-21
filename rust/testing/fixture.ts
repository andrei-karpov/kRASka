import {
  CL,
  IB,
  PF,
  CT,
  type Bookmark,
  type Section,
  type Row,
  type Startup,
  type Connection,
  type Data,
} from '../src/api'
import catalog from '../src/catalog.json'
const path = 'C:\\Program Files\\1cv8\\8.3.27.2342\\bin\\rac.exe'
export const tools = [{ id: 0, version: '8.3.27.2342', path }]
export const saved: Bookmark = {
  id: 'a',
  name: '127.0.0.1:1545',
  reserveEndpoints: [],
  savePasswords: false,
  agentStored: false,
  clusterStored: false,
  settings: {
    endpoint: '127.0.0.1:1545',
    agentEndpoint: 'localhost:1540',
    racPath: path,
    rasPath: path.replace('rac.exe', 'ras.exe'),
    agentUser: '',
    agentKey: '',
    clusterUser: '',
    clusterKey: '',
    useWindowsAuthentication: false,
    launchLocalRas: false,
  },
}
export const settings: Startup = {
  ...catalog,
  connections: [saved],
  selectedConnectionId: 'a',
  autoRefreshSeconds: 0,
  treeWidth: 320,
  windows: true,
  theme: 'Dark',
  warnings: [],
  grids: {},
  variables: {},
  rasServiceName: 'RAS',
  updateRepository: 'example/demo',
}
export const cluster = { cluster: 'cluster-one', name: 'Локальный кластер', host: 'localhost', port: '1541' }
export const rowSets: Record<string, Row[]> = {
  [CL]: [cluster],
  [IB]: [
    {
      infobase: 'hr',
      name: 'Зарплата и управление персоналом',
      descr: 'Рабочая база',
      dbms: 'MS SQL',
      'db-server': 'db-01',
      'db-name': 'salary',
    },
    {
      infobase: 'books',
      name: 'Бухгалтерия предприятия',
      descr: 'Учебный контур',
      dbms: 'PostgreSQL',
      'db-server': 'db-02',
      'db-name': 'accounting',
    },
  ],
  [CT]: [{ name: 'Длительность вызовов' }, { name: 'Без потребителей' }],
  [PF]: [{ name: 'Профиль ограничений', descr: 'Общий доступ' }],
  'profile acl addin list': [{ name: 'Сканер', descr: 'Склад', hash: 'qZk+NkcGgWq6PiVxeFDCbJzQ2J0=' }],
  'profile acl module list': [
    { name: 'Отчёт', descr: 'Для отдела продаж', hash: 'qZk+NkcGgWq6PiVxeFDCbJzQ2J0=' },
  ],
  'server list': [{ server: 'worker', name: 'Рабочий сервер' }],
  'manager list': [{ manager: 'manager', name: 'Менеджер' }],
}
export const connection: Connection = {
  generation: '1',
  commands: catalog.sections.flatMap((s: Section) =>
    [s.listCommand, s.infoCommand, s.updateCommand, s.createCommand, s.deleteCommand].filter(
      (v): v is string => !!v,
    ),
  ),
  rows: [cluster],
  windows: false,
  endpoint: saved.name,
  version: '8.3.27',
  settings: saved.settings,
}
export const calls: { op: string; data: Data; request: number }[] = []
export async function handler(command: string, payload?: unknown): Promise<unknown> {
  if (command === 'clients') return tools
  if (command === 'choose_client') return tools[0]
  if (command === 'pick_profile_hash') {
    if ((payload as Data).kind === 'module')
      return [{ name: 'Сводный отчёт.erf', hash: 'qvTGHdzF6KLavt4PO0gs2a6pQ00=' }]
    return [
      { name: 'win64/scanner.dll', hash: 'qvTGHdzF6KLavt4PO0gs2a6pQ00=' },
      { name: 'linux64/scanner.so', hash: 'o8thf2zYj9ZYxHLKRvvA9r5hYlQ=' },
    ]
  }
  if (command !== 'admin') throw Error(command)
  const { op, data, request } = payload as { op: string; data: Data; request: number }
  calls.push({ op, data, request })
  if (op === 'startup') return settings
  if (op === 'saveServer') return { ...saved, ...data, id: data.id || 'new' }
  if (op === 'connect') return connection
  if (op === 'list') {
    if (data.section === 'counter values')
      return data.counter === 'Без потребителей'
        ? []
        : [
            { object: 'Пользователь 1', duration: '120' },
            { object: 'Пользователь 2', duration: '210' },
          ]
    return rowSets[String(data.section)] || []
  }
  if (op === 'restrictions') return { state: 'Jobs', title: 'Регламентные задания запрещены' }
  if (op === 'properties') {
    if (['profile acl module list', 'profile acl addin list'].includes(String(data.section))) {
      const fields = ['name', 'descr', 'hash'].map((name) => ({
        name,
        label: catalog.labels[name as keyof typeof catalog.labels] || name,
        group: 'Основное',
        fullWidth: name !== 'name',
        choices: [],
        locked: name === 'name' && !!data.row,
        value: (data.row as Row | undefined)?.[name] || '',
      }))
      return { row: data.row, fields, readOnly: false }
    }
    const counter = data.section === CT
    const flags = counter
      ? [
          'Время вызова',
          'Число вызовов',
          'Затраты процессора',
          'Объём памяти',
          'Число сеансов',
          'Время вызова СУБД',
          'Получено данных',
          'Передано данных',
          'Объём ответа',
          'Время соединения',
          'Время ожидания',
        ]
      : ['Режим безопасности', 'Разрешить расширения']
    const fields = [
      {
        name: 'name',
        label: 'Имя',
        group: 'Основное',
        value: (data.row as Row)?.name,
        choices: [],
        fullWidth: true,
      },
      { name: 'descr', label: 'Описание', group: 'Основное', value: 'Пример', choices: [], fullWidth: true },
      ...flags.map((label, i) => ({
        name: 'metric' + i,
        group: counter ? 'Показатели' : 'Основное',
        label,
        choices: [],
        yes: 'analyze',
        no: 'not-analyze',
        value: i === 0 ? 'analyze' : 'not-analyze',
      })),
    ]
    return { row: data.row, fields, readOnly: false }
  }
  if (op === 'ibAuth') return { user: '', remember: false }
  if (op === 'profilePlan') return { summary: 'Добавить 601 запись. Удалить 1 запись.', handle: 'approved' }
  if (op === 'journal') return []
  return 'Готово'
}
