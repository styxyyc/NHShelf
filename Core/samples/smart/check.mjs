import assert from 'node:assert/strict'
import {readFileSync, writeFileSync} from 'node:fs'
import {execFileSync} from 'node:child_process'
import {createRequire, stripTypeScriptTypes} from 'node:module'
import {join, delimiter} from 'node:path'

const [out, java, stdlib, arkSource] = process.argv.slice(2)
const read = path => readFileSync(path, 'utf8')
const sample = JSON.parse(read(new URL('./request.json', import.meta.url)))
const cases = JSON.parse(read(new URL('./cases.json', import.meta.url)))
const requests = cases.map(test => ({
  op: sample.op, items: test.items ?? sample.items, rule: test.rule ?? sample.rule
}))
const input = join(out, 'requests.ndjson')
writeFileSync(input, requests.map(request => JSON.stringify(request)).join('\n')+'\n')

function verify(name, results) {
  assert.equal(results.length, cases.length, name)
  cases.forEach(({name: id, expected}, i) => assert.deepEqual(results[i], expected, name+' / '+id))
  console.log('PASS '+name+' / '+results.length+' cases')
}
function run(command, args) {
  const text = execFileSync(command, args, {cwd:out, encoding:'utf8', windowsHide:true})
  return text.trim().split(/\r?\n/).map(line => JSON.parse(line))
}
verify('Windows C# SmartRules', run('dotnet', [join(out,'win','Check.dll'), input]))
verify('Kotlin CorePage + desktop JVM JNI', run(java, [
  '-Djava.library.path='+out, '-cp', join(out,'classes')+delimiter+stdlib,
  'io.github.styxyyc.nhshelf.SmartCheckKt', input
]))

// Keep calculate() intact. Node's encodeInto requires a destination, ArkTS returns bytes.
const native = createRequire(import.meta.url)(join(out,'oh.node'))
globalThis.smartHost = {discovery:native.discovery, util:{TextEncoder:class {
  encodeInto(text) { return new TextEncoder().encode(text) }
}}}
const ark = read(arkSource)
  .replace("import { util } from '@kit.ArkTS'", 'const {util,discovery}=globalThis.smartHost')
  .replace("import { discovery } from './NativeShelf'", '')
const js = stripTypeScriptTypes(ark)
const {calculate} = await import('data:text/javascript;base64,'+Buffer.from(js).toString('base64'))
verify('ArkTS calculate source + Node N-API', requests.map(request => {
  try { return JSON.parse(calculate(request)) }
  catch (e) {
    if (e.message !== 'Invalid catalog or shelf document') throw e
    return null
  }
}))
