import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import path from 'node:path'
import { Ajv2020, type ValidateFunction } from 'ajv/dist/2020.js'
import addFormats from 'ajv-formats'
import { parse } from 'yaml'

// Checks every response against contracts/openapi (dev-standards §9.1). Schemas keep their file's own $ref paths.

const specDir = path.resolve(import.meta.dirname, '..', '..', '..', 'contracts', 'openapi')
const base = 'https://hivespace.test/openapi/'

const ajv = new Ajv2020({ strict: false, allErrors: true })
addFormats.default(ajv)

const load = (file: string) => {
  const spec = parse(readFileSync(path.join(specDir, file), 'utf8'))
  ajv.addSchema(spec, base + file, undefined, false)
  return spec
}

load('shared/components.yaml')
const specs = ['identity.yaml', 'catalog.yaml', 'search-ai.yaml'].map((file) => ({ file, paths: load(file).paths as Record<string, any> }))

const pointer = (...keys: string[]) => keys.map((k) => '/' + encodeURIComponent(k.replaceAll('~', '~0').replaceAll('/', '~1'))).join('')

/** The spec path a request path matches; one without parameters wins over one with them. */
function findPath(requestPath: string) {
  const parts = requestPath.split('/')
  const candidates = specs.flatMap(({ file, paths }) => Object.keys(paths).map((template) => ({ file, template, item: paths[template] })))
  return candidates
    .filter(({ template }) => {
      const wanted = template.split('/')
      return wanted.length === parts.length && wanted.every((w, i) => w.startsWith('{') || w === parts[i])
    })
    .sort((a, b) => a.template.split('{').length - b.template.split('{').length)[0]
}

/** Fails when the operation, its status or the body is not what the spec says. Paths outside /v1 are not in the specs. */
export function assertMatchesSpec(method: string, route: string, status: number, body: unknown): void {
  const requestPath = route.split('?')[0]
  if (!requestPath.startsWith('/v1/')) return

  const found = findPath(requestPath)
  const verb = method.toLowerCase()
  const where = `${method} ${requestPath} -> ${status}`
  assert.ok(found?.item[verb], `${where}: no such operation in contracts/openapi`)

  const responses = found.item[verb].responses
  const key = responses[status] ? String(status) : 'default'
  assert.ok(responses[key], `${where}: ${found.file} does not list this status`)

  if (!responses[key].content) {
    assert.equal(body, undefined, `${where}: ${found.file} lists no body for this status`)
    return
  }

  const ref = base + found.file + '#' + pointer('paths', found.template, verb, 'responses', key, 'content', 'application/json', 'schema')
  const validate = ajv.getSchema(ref) as ValidateFunction | undefined
  assert.ok(validate, `${where}: no schema at ${ref}`)
  assert.ok(validate(body), `${where} does not match ${found.file}: ${ajv.errorsText(validate.errors)}\n${JSON.stringify(body)}`)
}
