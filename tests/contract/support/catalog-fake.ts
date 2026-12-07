import path from 'node:path'
import * as grpc from '@grpc/grpc-js'
import * as protoLoader from '@grpc/proto-loader'

// A fake Catalog over contracts/proto for the Search-AI contract tests (FEAT-018): it serves a fixed category tree and no
// products, so Search-AI's start-up sync loads the tree and the steps seed products through the event consumers.
//
// 1 Thời trang > 11 Áo > 111 Áo khoác, 12 Quần; 2 Điện tử; 3 Sách.
const tree = [
  { id: 1, nameVi: 'Thời trang', nameEn: 'Fashion', position: 0, imageUrl: 'https://example.com/fashion.jpg' },
  { id: 2, nameVi: 'Điện tử', nameEn: 'Electronics', position: 1 },
  { id: 3, nameVi: 'Sách', nameEn: 'Books', position: 2 },
  { id: 11, parentId: 1, nameVi: 'Áo', nameEn: 'Tops', position: 0 },
  { id: 12, parentId: 1, nameVi: 'Quần', nameEn: 'Bottoms', position: 1 },
  { id: 111, parentId: 11, nameVi: 'Áo khoác', nameEn: 'Jackets', position: 0 },
]

const protoRoot = path.resolve(import.meta.dirname, '..', '..', '..', 'contracts', 'proto')

export interface FakeCatalog {
  /** host:port, as CATALOG_GRPC takes it. */
  address: string
  stop(): Promise<void>
}

export async function startFakeCatalog(): Promise<FakeCatalog> {
  const definition = protoLoader.loadSync('hivespace/catalog/v1/catalog.proto', { includeDirs: [protoRoot], longs: Number })
  const loaded = grpc.loadPackageDefinition(definition) as any
  const service = loaded.hivespace.catalog.v1.CatalogService.service as grpc.ServiceDefinition

  const server = new grpc.Server()
  server.addService(service, {
    ListCategoryTree: (call: grpc.ServerWritableStream<unknown, unknown>) => {
      for (const node of tree) call.write(node)
      call.end()
    },
    ListProducts: (_: unknown, callback: grpc.sendUnaryData<unknown>) => callback(null, { products: [], nextAfterProductId: '' }),
  })
  const port = await new Promise<number>((resolve, reject) => {
    server.bindAsync('127.0.0.1:0', grpc.ServerCredentials.createInsecure(), (error, bound) => (error ? reject(error) : resolve(bound)))
  })
  return { address: `127.0.0.1:${port}`, stop: async () => server.forceShutdown() }
}
