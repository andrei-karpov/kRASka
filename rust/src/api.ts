import { invoke } from '@tauri-apps/api/core'
export type Row = Record<string, string>
export type Data = Record<string, unknown>
export type Client = { id: number; version: string; path: string }
export type Settings = {
  racPath: string
  rasPath: string
  endpoint: string
  agentEndpoint: string
  useWindowsAuthentication: boolean
  launchLocalRas: boolean
  clusterUser: string
  clusterKey: string
  agentUser: string
  agentKey: string
}
export type Bookmark = {
  id: string
  name: string
  settings: Settings
  reserveEndpoints: string[]
  savePasswords: boolean
  agentStored: boolean
  clusterStored: boolean
}
export type Section = {
  title: string
  listCommand: string
  key: string
  mode: string
  createCommand: string | null
  updateCommand: string | null
  deleteCommand: string | null
  infoCommand: string | null
}
export type Grid = {
  hidden: string[]
  order: string[]
  widths: Record<string, number>
  stretch: string[]
  sort: string
}
export type Startup = {
  connections: Bookmark[]
  theme: string
  sections: Section[]
  labels: Row
  warnings: string[]
  windows: boolean
  treeWidth: number
  autoRefreshSeconds: number
  grids: Record<string, Grid>
  variables: Row
  rasServiceName: string
  updateRepository: string
  selectedConnectionId: string
}
export type Connection = {
  generation: string
  commands: string[]
  endpoint: string
  rows: Row[]
  notice?: string
  settings: Settings
  version: string
  windows: boolean
}
export type Ctx = { cluster?: string; server?: string; infobase?: string; manager?: string; profile?: string }
export type Node = { id: string; ctx: Ctx; section: string; row?: Row }
export type Field = {
  name: string
  label: string
  group: string
  fullWidth: boolean
  value?: string
  required: boolean
  description: string
  syntax: string
  secret: boolean
  isFlag: boolean
  choices: string[]
  yes?: string
  no?: string
  locked: boolean
}
export type Properties = {
  fields: Field[]
  row: Row | null
  readOnly: boolean
  help: string
  command: string
}
export type Auth = { user: string; remember: boolean; stored: boolean }
export type Rule = {
  base: string
  user: string
  app: string
  state: string
  minCurrentCallSeconds: number
  minSleepMinutes: number
  excludedUsers: string
  excludedApps: string
  excludedBases: string
}
export const emptyRule: Rule = {
  base: '',
  user: '',
  app: '',
  state: 'all',
  minCurrentCallSeconds: 0,
  minSleepMinutes: 0,
  excludedUsers: '',
  excludedApps: '',
  excludedBases: '',
}
export const clients = () => invoke<Client[]>('clients')
export const choose = () => invoke<Client | null>('choose_client')
export type ProfileHash = { name: string; hash: string }
export type HashKind = 'module' | 'addin'
export const pickProfileHash = (kind: HashKind) => invoke<ProfileHash[] | null>('pick_profile_hash', { kind })
let seq = 0
export const ticket = () => ++seq
export const call = <T = unknown>(op: string, data: Data = {}, request = ticket()) =>
  invoke<T>('admin', { op, data, request })
export const cancel = (request: number) => call('cancel', {}, request)
export const message = (e: unknown) => (e instanceof Error ? e.message : String(e))
export const ROOT: Node = { id: '', ctx: {}, section: '' }
export const CL = 'cluster list',
  IB = 'infobase summary list',
  PF = 'profile list',
  CT = 'counter list',
  SESSION = 'session list',
  CON = 'connection list'
export const expandable = [CL, IB, 'server list', 'manager list', CT, PF]
export const display = (row: Row, s?: Section) =>
  row.name || row.alias || row[s?.key ?? ''] || Object.values(row)[0] || ''
export const folderKey = (n: Node) => JSON.stringify([n.id, n.section, n.ctx])
export const nodeKey = (n: Node) => folderKey(n) + (n.row ? JSON.stringify(n.row) : '')
export const clusterNode = (id: string): Node => ({ id, section: CL, ctx: {} })
export function children(n: Node, sections: Section[], commands: string[]): Node[] {
  const { id, section, row } = n
  if (!id) return []
  const ctx = { ...n.ctx }
  let names: string[] = []
  if (!section) names = [CL, 'agent admin list']
  else if (!row) return []
  else if (section === CL) {
    ctx.cluster = row.cluster
    names = [
      IB,
      'server list',
      'cluster admin list',
      'manager list',
      'process list',
      SESSION,
      'lock list',
      CON,
      PF,
      'service list',
      CT,
      'limit list',
    ]
  } else if (section === IB) {
    ctx.infobase = row.infobase
    names = [SESSION, CON, 'lock list', 'binary-data-storage list']
  } else if (section === 'server list') {
    ctx.server = row.server
    names = ['rule list', 'service-setting list']
  } else if (section === 'manager list') {
    ctx.manager = row.manager
    names = ['service list']
  } else if (section === PF) {
    ctx.profile = row.name
    names = sections.map((s) => s.listCommand).filter((s) => s.startsWith('profile acl '))
  }
  return names.filter((c) => commands.includes(c)).map((section) => ({ id, section, ctx }))
}
