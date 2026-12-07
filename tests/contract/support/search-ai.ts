import { spawn, execFileSync } from 'node:child_process'
import path from 'node:path'
import { PostgreSqlContainer } from '@testcontainers/postgresql'
import pg from 'pg'
import { startFakeCatalog } from './catalog-fake.ts'
import { freePort, type RunningService } from './service.ts'

const serviceDir = path.resolve(import.meta.dirname, '..', '..', '..', 'services', 'search-ai')
const python = path.join(serviceDir, '.venv', ...(process.platform === 'win32' ? ['Scripts', 'python.exe'] : ['bin', 'python']))

export interface SeedProduct {
  title: string
  description: string
  category: number
  prices: number[]
  shop: string
  /** Creation time, as minutes after the first product: a higher value is newer. */
  minutes: number
}

/** Starts Search-AI (FastAPI under uvicorn) with its own Postgres and a fake Catalog. */
export async function startSearchAi(): Promise<RunningService> {
  execFileSync('uv', ['sync', '--frozen'], { cwd: serviceDir, stdio: 'inherit' })
  const catalog = await startFakeCatalog()
  const postgres = await new PostgreSqlContainer('pgvector/pgvector:pg17').start()
  const db = new pg.Pool({ connectionString: postgres.getConnectionUri() })
  const port = await freePort()
  const baseUrl = `http://127.0.0.1:${port}`
  const env = { ...process.env, DATABASE_URL: postgres.getConnectionUri(), CATALOG_GRPC: catalog.address, ConnectionStrings__messaging: '' }

  const output: string[] = []
  // psycopg's async mode cannot use the loop uvicorn picks on Windows.
  const args = ['-m', 'uvicorn', 'search_ai.main:app', '--host', '127.0.0.1', '--port', String(port), '--loop', 'asyncio:SelectorEventLoop']
  // seed() blocks this process, so it cannot see an idle connection being closed: keep it open longer than any seed.
  const child = spawn(python, [...args, '--timeout-keep-alive', '120'], { cwd: serviceDir, env })
  for (const stream of [child.stdout, child.stderr]) {
    stream.on('data', (chunk: Buffer) => {
      output.push(chunk.toString())
      if (output.length > 200) output.shift()
    })
  }
  const exited = new Promise<number | null>((resolve) => child.once('exit', resolve))

  const stop = async () => {
    child.kill()
    await Promise.race([exited, new Promise((r) => setTimeout(r, 5000))])
    await catalog.stop()
    await db.end()
    await postgres.stop()
  }

  const seed = (products: SeedProduct[]) => {
    execFileSync(python, [path.join('tests', 'seed.py')], { cwd: serviceDir, env, input: JSON.stringify(products), stdio: ['pipe', 'inherit', 'inherit'] })
  }

  // Ready once the start-up sync has loaded the tree.
  const deadline = Date.now() + 120_000
  while (Date.now() < deadline && child.exitCode === null) {
    try {
      if ((await fetch(`${baseUrl}/v1/search/categories/top`)).ok) return { baseUrl, db, stop, seed }
    } catch {
      // not listening yet
    }
    await new Promise((r) => setTimeout(r, 500))
  }
  await stop()
  throw new Error(`search-ai did not become ready\n${output.join('')}`)
}
