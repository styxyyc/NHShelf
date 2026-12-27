// 只加载可移植 ArkTS 子集，直接执行产品源文件，不在测试里重写业务逻辑。
import { registerHooks, stripTypeScriptTypes } from 'node:module'
import { readFileSync, existsSync } from 'node:fs'
registerHooks({
  resolve(spec, ctx, next) {
    if (ctx.parentURL?.endsWith('.ets') && spec.startsWith('.') && existsSync(new URL(spec + '.ets', ctx.parentURL))) {
      return { url: new URL(spec + '.ets', ctx.parentURL).href, shortCircuit: true }
    }
    return next(spec, ctx)
  },
  load(url, ctx, next) {
    if (url.endsWith('.ets')) {
      const raw = readFileSync(new URL(url), 'utf8')
      const source = stripTypeScriptTypes(raw.replace(/^\s*import type [^\n]+/gm, '').replace(/^@Concurrent\s*$/gm,''), { mode: 'transform', sourceUrl: url })
      return { format: 'module', shortCircuit: true, source }
    }
    return next(url, ctx)
  }
})
