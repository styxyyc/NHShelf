import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { execFileSync } from 'node:child_process'

const read = path => readFileSync(new URL('../' + path, import.meta.url), 'utf8')
const { schemaVersion, channel, releaseBase, clients } = JSON.parse(read('versions.json'))
const prefixes = { windows: 'v', android: 'android-v', ios: 'ios-v', harmonyos: 'harmonyos-v' }
const legacy = new Set(['ios-v1.6.0-7', 'harmonyos-v1.5.0-11'])
const versionPattern = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/
const positive = n => Number.isSafeInteger(n) && n > 0
const api = path => JSON.parse(execFileSync('gh', ['api', 'repos/styxyyc/NHShelf/' + path], { encoding: 'utf8' }))
assert.equal(schemaVersion, 1)
assert.equal(channel, 'stable')
assert.equal(releaseBase, 'https://github.com/styxyyc/NHShelf/releases/tag/')
assert.deepEqual(Object.keys(clients).sort(), Object.keys(prefixes).sort())

for (const [id, c] of Object.entries(clients)) {
  assert.match(c.version, versionPattern)
  assert.match(c.coreVersion, versionPattern)
  assert.match(c.commit, /^[0-9a-f]{40}$/)
  assert.ok(positive(c.abiVersion) && c.shelfExchange.length && c.shelfExchange.every(positive))
  assert.ok(c.system && c.platform && typeof c.requiresSigning === 'boolean')
  assert.ok(c.packages.length && c.checksums)
  if (id === 'ios') assert.match(c.internal.CFBundleVersion, /^[1-9]\d*$/)
  if (['android', 'harmonyos'].includes(id)) assert.ok(positive(c.internal.versionCode))
  const tag = prefixes[id] + c.version
  assert.ok(c.tag === tag || (legacy.has(c.tag) && c.tag.startsWith(tag + '-')), c.tag)
  const link = '[' + c.version + '](' + releaseBase + c.tag + ')'
  for (const file of ['README.md', 'README.en.md', 'README.ja.md']) {
    const rows = read(file).split('\n').filter(line => line.includes(link))
    assert.equal(rows.length, 1, file + ' ' + id)
    assert.ok(rows[0].startsWith('| **' + c.platform), file + ' ' + id)
  }
  const system = c.system + (c.arch ? ' ' + c.arch : '')
  const row = [c.platform, link, system, c.coreVersion, c.abiVersion, c.shelfExchange.join(', ')]
  assert.ok(read('COMPATIBILITY.md').split('\n').includes('| ' + row.join(' | ') + ' |'), id)
  if (process.argv.includes('--github')) {
    const release = api('releases/tags/' + c.tag)
    assert.ok(!release.draft && !release.prerelease)
    assert.equal(release.name, 'NHShelf ' + c.platform + ' ' + c.version)
    assert.equal(api('commits/' + c.tag).sha, c.commit)
    for (const name of [...c.packages, c.checksums]) {
      assert.ok(release.assets.some(a => a.name === name && a.state === 'uploaded' && a.size > 0), name)
    }
  }
  console.log(id, c.version, 'OK')
}
