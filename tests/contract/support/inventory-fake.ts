import path from 'node:path'
import * as grpc from '@grpc/grpc-js'
import * as protoLoader from '@grpc/proto-loader'

// A fake Inventory over contracts/proto for the catalog contract tests (FEAT-013 D-13). It keeps stock in memory with the
// same rules as services/inventory/internal/domain, so a change applies all or nothing and a conflict is reported the way
// the real service reports it (design §3.7). It records every call with its `authorization` metadata.

export interface FakeStock {
  onHand: number
  reserved: number
  retired: boolean
}

export interface RecordedCall {
  method: 'GetAvailability' | 'GetStock' | 'ApplyStockChanges'
  authorization?: string
  /** ApplyStockChanges only. */
  targets: { variantId: string; onHand: number }[]
  retire: string[]
}

export interface FakeInventory {
  address: string
  calls: RecordedCall[]
  /** The calls that asked for a stock change, whether or not it was applied. */
  changes(): RecordedCall[]
  set(variantId: string, onHand: number, reserved?: number): void
  get(variantId: string): FakeStock | undefined
  /** Every call fails with UNAVAILABLE. */
  fail(): void
  /** Every call answers after this long; a call the client gave up on changes nothing. */
  delay(milliseconds: number): void
  reset(): void
  stop(): Promise<void>
}

const protoRoot = path.resolve(import.meta.dirname, '..', '..', '..', 'contracts', 'proto')

type Unary = grpc.ServerUnaryCall<any, any>

export async function startFakeInventory(): Promise<FakeInventory> {
  const definition = protoLoader.loadSync('hivespace/inventory/v1/inventory.proto', {
    includeDirs: [protoRoot],
    longs: Number,
    defaults: true,
    arrays: true,
  })
  const loaded = grpc.loadPackageDefinition(definition) as any
  const service = loaded.hivespace.inventory.v1.InventoryService.service as grpc.ServiceDefinition

  const stock = new Map<string, FakeStock>()
  const appliedChanges = new Set<string>()
  const calls: RecordedCall[] = []
  let unavailable = false
  let delayMs = 0

  const level = (variantId: string) => {
    const s = stock.get(variantId)!
    return { variantId, onHand: s.onHand, reserved: s.reserved, available: s.retired ? 0 : s.onHand - s.reserved, retired: s.retired }
  }

  /** Records the call, then answers it as the current availability and delay settings say. */
  function handle(method: RecordedCall['method'], answer: (request: any) => unknown) {
    return (call: Unary, callback: grpc.sendUnaryData<unknown>) => {
      calls.push({
        method,
        authorization: call.metadata.get('authorization')[0]?.toString(),
        targets: (call.request.targets ?? []).map((t: any) => ({ variantId: t.variantId, onHand: t.onHand })),
        retire: [...(call.request.retireVariantIds ?? [])],
      })
      const respond = () => {
        if (call.cancelled) return
        if (unavailable) return callback({ code: grpc.status.UNAVAILABLE, details: 'inventory is unavailable' })
        try {
          callback(null, answer(call.request))
        } catch (error) {
          callback(error as grpc.ServiceError)
        }
      }
      if (delayMs > 0) setTimeout(respond, delayMs).unref()
      else respond()
    }
  }

  function applyStockChanges(request: { changeId: string; targets: { variantId: string; onHand: number }[]; retireVariantIds: string[] }) {
    const named = [...request.targets.map((t) => t.variantId), ...request.retireVariantIds]
    if (!appliedChanges.has(request.changeId)) {
      const conflicts: Conflict[] = []
      for (const t of request.targets) {
        const s = stock.get(t.variantId)
        if (s?.retired) conflicts.push({ type: 'RETIRED', variantId: t.variantId, reserved: s.reserved })
        else if (t.onHand < (s?.reserved ?? 0)) conflicts.push({ type: 'BELOW_RESERVED', variantId: t.variantId, reserved: s!.reserved })
      }
      for (const id of request.retireVariantIds) {
        const reserved = stock.get(id)?.reserved ?? 0
        if (reserved > 0) conflicts.push({ type: 'HAS_RESERVATIONS', variantId: id, reserved })
      }
      if (conflicts.length > 0) throw stockConflict(conflicts)

      for (const t of request.targets) stock.set(t.variantId, { reserved: 0, retired: false, ...stock.get(t.variantId), onHand: t.onHand })
      for (const id of request.retireVariantIds) stock.set(id, { onHand: 0, reserved: 0, ...stock.get(id), retired: true })
      appliedChanges.add(request.changeId)
    }
    return { items: named.filter((id) => stock.has(id)).map(level) }
  }

  const server = new grpc.Server()
  server.addService(service, {
    GetAvailability: handle('GetAvailability', (request: { variantIds: string[] }) => ({
      items: request.variantIds.filter((id) => stock.has(id)).map((id) => ({ variantId: id, available: level(id).available })),
    })),
    GetStock: handle('GetStock', (request: { variantIds: string[] }) => ({ items: request.variantIds.filter((id) => stock.has(id)).map(level) })),
    ApplyStockChanges: handle('ApplyStockChanges', applyStockChanges),
  })
  const port = await new Promise<number>((resolve, reject) => {
    server.bindAsync('127.0.0.1:0', grpc.ServerCredentials.createInsecure(), (error, bound) => (error ? reject(error) : resolve(bound)))
  })

  return {
    address: `http://127.0.0.1:${port}`,
    calls,
    changes: () => calls.filter((c) => c.method === 'ApplyStockChanges'),
    set: (variantId, onHand, reserved = 0) => void stock.set(variantId, { onHand, reserved, retired: false }),
    get: (variantId) => stock.get(variantId),
    fail: () => void (unavailable = true),
    delay: (milliseconds) => void (delayMs = milliseconds),
    reset: () => {
      stock.clear()
      appliedChanges.clear()
      calls.length = 0
      unavailable = false
      delayMs = 0
    },
    stop: async () => server.forceShutdown(),
  }
}

// ---- google.rpc.Status with its details, in the grpc-status-details-bin trailer (dev-standards §6.1 rule 4) ----

interface Conflict { type: 'BELOW_RESERVED' | 'HAS_RESERVATIONS' | 'RETIRED'; variantId: string; reserved: number }

function stockConflict(conflicts: Conflict[]): grpc.ServiceError {
  const code = grpc.status.FAILED_PRECONDITION
  const message = 'stock conflict'
  const errorInfo = Buffer.concat([field(1, 'inventory.stock_conflict'), field(2, 'inventory')])
  const failure = Buffer.concat(
    conflicts.map((c) => field(1, Buffer.concat([field(1, c.type), field(2, c.variantId), field(3, String(c.reserved))]))),
  )
  const any = (type: string, value: Buffer) => Buffer.concat([field(1, `type.googleapis.com/google.rpc.${type}`), field(2, value)])
  const status = Buffer.concat([
    Buffer.from([0x08, code]),
    field(2, message),
    field(3, any('ErrorInfo', errorInfo)),
    field(3, any('PreconditionFailure', failure)),
  ])
  const metadata = new grpc.Metadata()
  metadata.set('grpc-status-details-bin', status)
  return Object.assign(new Error(message), { code, details: message, metadata })
}

/** One length-delimited protobuf field (strings, bytes and nested messages). */
function field(number: number, value: string | Buffer): Buffer {
  const bytes = typeof value === 'string' ? Buffer.from(value) : value
  return Buffer.concat([varint((number << 3) | 2), varint(bytes.length), bytes])
}

function varint(value: number): Buffer {
  const out: number[] = []
  for (; value > 0x7f; value >>>= 7) out.push((value & 0x7f) | 0x80)
  out.push(value)
  return Buffer.from(out)
}
