// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, within, waitFor } from '@testing-library/react'
import { beforeEach, afterEach, expect, it, vi } from 'vitest'
import { invoke } from '@tauri-apps/api/core'
import App from './App'
import { calls, handler, settings, connection, saved } from '../testing/fixture'
import { IB, PF, CT, CL, children, clusterNode } from './api'
vi.mock('@tauri-apps/api/core', () => ({ invoke: vi.fn() }))
const ipc = vi.mocked(invoke)
const press = (s: string) => fireEvent.click(screen.getByTitle(s))
const nav = () => within(screen.getByRole('navigation'))
const table = () => within(screen.getByRole('table'))
const dialog = () => within(screen.getByRole('dialog'))
async function choose(s: string) {
  fireEvent.click(await nav().findByText(s))
}
async function enter() {
  press('Подключить')
  await choose('Локальный кластер')
}
beforeEach(async () => {
  calls.length = 0
  ipc.mockReset().mockImplementation(handler as typeof invoke)
  render(<App />)
  await nav().findByText(saved.name)
})
afterEach(cleanup)

it('quick: maps all 24 original sections to their correct owners and respects help', () => {
  const n = { ...clusterNode('a'), row: connection.rows[0] }
  const sections = children(n, settings.sections, connection.commands)
  expect(sections).toHaveLength(12)
  const paths = sections.flatMap((s) =>
    children(
      { ...s, row: { name: 'A', server: 's', manager: 'm', infobase: 'b' } },
      settings.sections,
      connection.commands,
    ),
  )
  expect(paths.filter((c) => c.ctx.profile === 'A')).toHaveLength(6)
  expect(paths.filter((c) => c.ctx.infobase === 'b')).toHaveLength(4)
  expect(paths.filter((c) => c.ctx.server === 's')).toHaveLength(2)
  expect(paths.filter((c) => c.ctx.manager === 'm')).toHaveLength(1)
  expect(children(n, settings.sections, [IB]).map((c) => c.section)).toEqual([IB])
  expect(
    new Set([
      CL,
      'agent admin list',
      'counter values',
      ...sections.map((n) => n.section),
      ...paths.map((n) => n.section),
    ]).size,
  ).toBe(24)
})
it('quick: restores disconnected servers and opens an independent copy without saved passwords', () => {
  expect(calls.some((c) => c.op === 'connect')).toBe(false)
  press('Копировать сервер')
  expect((dialog().getByLabelText('Имя сервера') as HTMLInputElement).value).toContain('копия')
  expect((dialog().getByLabelText('Сохранять пароли') as HTMLInputElement).checked).toBe(false)
  expect(dialog().getAllByRole('tab')).toHaveLength(3)
  fireEvent.click(dialog().getByText('Платформа и RAS'))
  fireEvent.click(dialog().getByText('Запускать локальный RAS'))
  expect(dialog().getByLabelText('Адрес агента 1С')).toBeTruthy()
})
it('resolves a restriction only on selection and keeps the separate IB authentication tab', async () => {
  await enter()
  await choose('Информационные базы')
  await nav().findByText('Бухгалтерия предприятия')
  expect(calls.filter((c) => c.op === 'restrictions')).toHaveLength(0)
  await choose('Зарплата и управление персоналом')
  await screen.findByTitle('Регламентные задания запрещены')
  expect(calls.filter((c) => c.op === 'restrictions')).toHaveLength(1)
  press('Свойства')
  fireEvent.click(await dialog().findByText('Авторизация'))
  expect(dialog().getByLabelText('Администратор ИБ')).toBeTruthy()
})
it('refreshes only the edited infobase restriction when its summary is unchanged', async () => {
  await enter()
  await choose('Информационные базы')
  await choose('Зарплата и управление персоналом')
  await screen.findByTitle('Регламентные задания запрещены')
  press('Свойства')
  fireEvent.click(await dialog().findByText('Режим безопасности'))
  fireEvent.click(dialog().getByText('Сохранить'))
  const confirm = await dialog().findByText('Подтвердить')
  ipc.mockImplementation((async (cmd: string, payload: { op?: string }) => {
    const result = await handler(cmd, payload)
    if (payload?.op === 'restrictions') return { state: 'Free', title: 'Ограничений нет' }
    return result
  }) as typeof invoke)
  fireEvent.click(confirm)
  await screen.findByTitle('Ограничений нет')
  expect(screen.queryByTitle('Регламентные задания запрещены')).toBeNull()
  const reads = calls.filter((c) => c.op === 'restrictions')
  expect(reads).toHaveLength(2)
  expect(reads[1].data.row).toEqual(reads[0].data.row)
})
it('filters and sorts actual rows', async () => {
  await enter()
  await choose('Информационные базы')
  await table().findByText('Бухгалтерия предприятия')
  fireEvent.change(screen.getByLabelText('Поиск'), { target: { value: 'Бухгал' } })
  expect(table().queryByText('Зарплата и управление персоналом')).toBeNull()
  expect(table().getByText('Бухгалтерия предприятия')).toBeTruthy()
  fireEvent.change(screen.getByLabelText('Поиск'), { target: { value: '' } })
  fireEvent.click(table().getByTitle('name').querySelector('button')!)
  expect(table().getAllByRole('row')[1].textContent).toContain('Бухгалтерия')
})
it('keeps object actions on an empty counter, forbids row copy, renders all complementary switches', async () => {
  await enter()
  await choose('Счётчики потребления')
  await choose('Длительность вызовов')
  await screen.findByText('Пользователь 1')
  fireEvent.click(table().getByText('Пользователь 1'))
  press('Другие действия')
  expect((screen.getByText('Копировать потребителя') as HTMLButtonElement).disabled).toBe(false)
  fireEvent.keyDown(window, { key: 'Escape' })
  await choose('Без потребителей')
  await screen.findByText('У счётчика нет потребителей.')
  press('Другие действия')
  expect((screen.getByText('Копировать строку JSON') as HTMLButtonElement).disabled).toBe(true)
  fireEvent.keyDown(window, { key: 'Escape' })
  press('Свойства')
  fireEvent.click(await dialog().findByText('Показатели'))
  expect(dialog().getAllByRole('checkbox')).toHaveLength(11)
  fireEvent.click(dialog().getAllByRole('checkbox')[0])
  fireEvent.click(dialog().getByText('Команда'))
  await waitFor(() => expect(calls.at(-1)?.op).toBe('preview'))
  expect(calls.at(-1)?.data.values).toEqual({ metric0: 'not-analyze' })
  expect(calls.at(-1)?.data.section).toBe(CT)
})
async function openPermissions(section: string) {
  await enter()
  await choose('Профили безопасности')
  await choose('Профиль ограничений')
  await choose(section)
}

it('computes a module hash without saving, resets the preview and preserves the typed name', async () => {
  await openPermissions('Внешние модули')
  await table().findByText('Отчёт')
  press('Создать')
  const hash = (await dialog().findByLabelText('SHA-1 (Base64)')) as HTMLInputElement
  fireEvent.change(dialog().getByLabelText('Имя'), { target: { value: 'Обороты' } })
  fireEvent.change(hash, { target: { value: 'qZk+NkcGgWq6PiVxeFDCbJzQ2J0=' } })
  fireEvent.click(dialog().getByText('Сохранить'))
  await dialog().findByText('Подтвердить')
  fireEvent.click(dialog().getByText('Из файла…'))
  await dialog().findByText(/Сводный отчёт.erf/)
  expect(ipc).toHaveBeenCalledWith('pick_profile_hash', { kind: 'module' })
  expect(hash.value).toBe('qvTGHdzF6KLavt4PO0gs2a6pQ00=')
  expect(dialog().queryByText('Подтвердить')).toBeNull()
  expect(calls.some(({ op }) => op === 'save')).toBe(false)
  fireEvent.click(dialog().getByText('Сохранить'))
  fireEvent.click(await dialog().findByText('Подтвердить'))
  await waitFor(() =>
    expect(calls.find((c) => c.op === 'save')?.data.values).toEqual({
      name: 'Обороты',
      hash: 'qvTGHdzF6KLavt4PO0gs2a6pQ00=',
    }),
  )
})

it('updates an existing add-in only after an explicit library selection', async () => {
  await openPermissions('Внешние компоненты')
  fireEvent.click(await table().findByText('Сканер'))
  press('Свойства')
  const hash = (await dialog().findByLabelText('SHA-1 (Base64)')) as HTMLInputElement
  const before = hash.value
  fireEvent.click(dialog().getByText('Из файла…'))
  await dialog().findByText('linux64/scanner.so')
  expect(ipc).toHaveBeenCalledWith('pick_profile_hash', { kind: 'addin' })
  expect(hash.value).toBe(before)
  expect((dialog().getByText('Сохранить') as HTMLButtonElement).disabled).toBe(true)
  press('Отменить выбор библиотеки')
  expect(hash.value).toBe(before)
  fireEvent.click(dialog().getByText('Из файла…'))
  fireEvent.change(await dialog().findByRole('combobox'), { target: { value: '1' } })
  expect(hash.value).toBe('o8thf2zYj9ZYxHLKRvvA9r5hYlQ=')
  expect((dialog().getByLabelText('Имя') as HTMLInputElement).disabled).toBe(true)
  fireEvent.click(dialog().getByText('Сохранить'))
  fireEvent.click(await dialog().findByText('Подтвердить'))
  await waitFor(() =>
    expect(calls.find((c) => c.op === 'save')?.data).toMatchObject({
      section: 'profile acl addin list',
      ctx: { profile: 'Профиль ограничений' },
      row: { name: 'Сканер', descr: 'Склад' },
      values: { hash: 'o8thf2zYj9ZYxHLKRvvA9r5hYlQ=' },
    }),
  )
})

it('keeps the existing hash on cancellation or read failure, then accepts a newer file', async () => {
  await openPermissions('Внешние компоненты')
  fireEvent.click(await table().findByText('Сканер'))
  press('Свойства')
  const hash = (await dialog().findByLabelText('SHA-1 (Base64)')) as HTMLInputElement
  const chooseFile = () => fireEvent.click(dialog().getByText('Из файла…'))
  const old = hash.value
  ipc.mockResolvedValueOnce(null)
  await act(async () => {
    chooseFile()
  })
  expect(hash.value).toBe(old)
  expect(dialog().queryByRole('alert')).toBeNull()
  ipc.mockRejectedValueOnce('Ошибка чтения')
  chooseFile()
  await dialog().findByText('Ошибка чтения')
  expect(hash.value).toBe(old)
  ipc.mockResolvedValueOnce([{ name: 'Сканер.dll', hash: 'o8thf2zYj9ZYxHLKRvvA9r5hYlQ=' }])
  chooseFile()
  await dialog().findByText(/Сканер.dll/)
  expect(hash.value).toBe('o8thf2zYj9ZYxHLKRvvA9r5hYlQ=')
  fireEvent.change(hash, { target: { value: old } })
  expect(dialog().queryByText(/Сканер.dll/)).toBeNull()
  expect(calls.some((c) => c.op === 'save')).toBe(false)
})

it('quick: reports a saved profile with an unusual checksum without starting an import', async () => {
  await enter()
  await choose('Профили безопасности')
  await choose('Профиль ограничений')
  press('Другие действия')
  const warning = 'Внешняя компонента «Сканер» — 32 Б'
  ipc.mockResolvedValueOnce({ warning })
  fireEvent.click(screen.getByText('Сохранить профиль в JSON…'))
  await screen.findByText(/Внешняя компонента «Сканер»/)
  expect(screen.getByRole('status').textContent).toContain('Профиль «Профиль ограничений» сохранён')
  expect(screen.queryByRole('dialog')).toBeNull()
  press('Скрыть сведения о хешах')
  expect(screen.queryByText(/Внешняя компонента «Сканер»/)).toBeNull()
  expect(calls.some((c) => c.op === 'profileApply')).toBe(false)
})

it('requires a plan before updating security profiles', async () => {
  await enter()
  await choose('Профили безопасности')
  await choose('Профиль ограничений')
  press('Другие действия')
  fireEvent.click(screen.getByText('Загрузить профиль из JSON…'))
  fireEvent.click(dialog().getByText('Выбрать JSON и проверить'))
  await screen.findByText(/Добавить 601/)
  expect(calls.some((c) => c.op === 'profileApply')).toBe(false)
  fireEvent.click(dialog().getByText('Сохранить копию и применить'))
  await waitFor(() =>
    expect(
      calls.some((c) => c.op === 'profileApply' && c.data.handle === 'approved' && c.data.section === PF),
    ).toBe(true),
  )
})
it('does not replace a more recent selection with delayed data', async () => {
  await enter()
  let resolve!: (r: unknown) => void
  ipc.mockImplementationOnce(
    () =>
      new Promise((r) => {
        resolve = r
      }),
  )
  await choose('Информационные базы')
  await choose('Профили безопасности')
  await table().findByText('Профиль ограничений')
  await act(async () => resolve([{ name: 'Поздний ответ' }]))
  expect(table().queryByText('Поздний ответ')).toBeNull()
  expect(calls.some((c) => c.op === 'cancel')).toBe(true)
})
it('keeps a working connection after failed reconnection', async () => {
  await enter()
  await choose(saved.name)
  press('Другие действия')
  ipc.mockRejectedValueOnce('Нет ответа')
  fireEvent.click(screen.getByText('Переподключить'))
  await screen.findByRole('alert')
  await choose('Локальный кластер')
  expect(nav().getByText('Информационные базы')).toBeTruthy()
})
it('preserves independent connections during a slow request', async () => {
  let resolve!: (r: unknown) => void
  ipc.mockImplementationOnce(
    () =>
      new Promise((r) => {
        resolve = r
      }),
  )
  press('Подключить')
  press('Новый сервер')
  fireEvent.change(dialog().getByLabelText('Имя сервера'), { target: { value: 'Другой' } })
  fireEvent.click(dialog().getByText('Подключить'))
  await dialog().findByText('Подключение установлено.')
  fireEvent.click(dialog().getByText('Закрыть'))
  await act(async () => resolve({ ...connection, rows: [{ name: 'Другая запись', cluster: 'two' }] }))
  expect(nav().getByText('Другой')).toBeTruthy()
  expect(nav().getByText('Локальный кластер')).toBeTruthy()
})
it('changes theme and saves preferences without a server command', async () => {
  press('Сменить тему')
  await waitFor(() => expect(document.querySelector('[data-theme=light]')).toBeTruthy())
  expect(calls.at(-1)?.op).toBe('preferences')
})
it('does not allow deleting a registration without confirmation', async () => {
  await enter()
  await choose('Информационные базы')
  fireEvent.click(await table().findByText('Бухгалтерия предприятия'))
  press('Удалить')
  expect(dialog().getByText(/Данные СУБД сохранятся/)).toBeTruthy()
  fireEvent.click(dialog().getByText('Отмена'))
  expect(calls.some((c) => c.op === 'delete')).toBe(false)
})

it('cancels the request when closing a loading property form', async () => {
  await enter()
  let resolve!: (r: unknown) => void
  ipc.mockImplementationOnce(
    () =>
      new Promise((r) => {
        resolve = r
      }),
  )
  press('Свойства')
  expect(dialog().getByRole('status')).toBeTruthy()
  fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape' })
  expect(screen.queryByRole('dialog')).toBeNull()
  expect(calls.at(-1)?.op).toBe('cancel')
  await act(async () => resolve({ fields: [] }))
  expect(screen.queryByRole('dialog')).toBeNull()
})
it('can schedule a daily dry run and disable it without triggering a write', async () => {
  await enter()
  press('Другие действия')
  fireEvent.click(screen.getByText('Очистка сеансов…'))
  fireEvent.click(dialog().getByText('Расписание в открытой консоли'))
  fireEvent.change(dialog().getByLabelText(/Интервал, минут/), { target: { value: '0' } })
  fireEvent.click(dialog().getByText('Включить расписание'))
  fireEvent.click(dialog().getByText('Подтвердить'))
  press('Другие действия')
  fireEvent.click(screen.getByText('Остановить расписание'))
  expect(calls.find((c) => c.op === 'cleanup')).toBeUndefined()
})

it('restores selected rows by object key after a refresh and supports arrow keys', async () => {
  await enter()
  await choose('Информационные базы')
  const target = await table().findByText('Зарплата и управление персоналом')
  fireEvent.click(target)
  fireEvent.keyDown(target.closest('tr')!, { key: 'ArrowDown' })
  expect(table().getByText('Бухгалтерия предприятия').closest('tr')?.getAttribute('aria-selected')).toBe(
    'true',
  )
  press('Обновить')
  await waitFor(() => expect(screen.queryByRole('status')).toBeNull())
  expect(table().getByText('Бухгалтерия предприятия').closest('tr')?.getAttribute('aria-selected')).toBe(
    'true',
  )
  const item = nav().getByText('Информационные базы')
  fireEvent.keyDown(item, { key: 'ArrowDown' })
  await waitFor(() => expect(calls.some((c) => c.op === 'restrictions')).toBe(true))
})
it('keeps focus in the modal and returns it on Escape', () => {
  const button = screen.getByTitle('Настройки сервера')
  button.focus()
  fireEvent.click(button)
  const popup = screen.getByRole('dialog')
  fireEvent.keyDown(popup, { key: 'Tab', shiftKey: true })
  expect(document.activeElement).toBe(dialog().getByText('Подключить'))
  fireEvent.keyDown(popup, { key: 'Escape' })
  expect(document.activeElement).toBe(button)
})
it('asks for a missing cluster password before trying to connect', async () => {
  cleanup()
  ipc.mockImplementationOnce(async () => ({
    ...settings,
    connections: [{ ...saved, settings: { ...saved.settings, clusterUser: 'Operator' } }],
  }))
  render(<App />)
  await nav().findByText(saved.name)
  press('Подключить')
  expect(document.activeElement).toBe(dialog().getByLabelText('Пароль'))
  expect(calls.some((c) => c.op === 'connect')).toBe(false)
})
