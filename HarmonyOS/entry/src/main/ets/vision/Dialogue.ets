import { Line } from './Lettering'
import { chinese } from './Language'

// Keep short, adjacent sentences together when the language and reading direction agree.
// No context comes from another page or another book.
export function dialogueRun(start: number, blocks: Line[], sources: string[], known: Map<string,string>): string[] {
  const run: string[] = []
  let size = 0
  for (let n = start; n < Math.min(blocks.length,start + 4); n++) {
    const text = blocks[n].text
    size += text.length + 1
    if (size > 170 || sources[n] !== sources[start] || blocks[n].vertical !== blocks[start].vertical ||
      known.has(text) || run.includes(text) || /[\n\r\u2028\u2029]/.test(text)) break
    run.push(text)
  }
  return run
}

export function validReply(value: string): boolean {
  return !!value && value.length <= 1800 && !/<\|im_|<\/?think>|\u0000/.test(value)
}

// A missing line would shift every later balloon. In that case retry each line separately.
// Otherwise keep good lines and translate only suspicious ones again.
export function rememberDialogue(run: string[], value: string, target: string, known: Map<string,string>): void {
  const lines = value.trim().split(/\r?\n/)
  if (lines.length !== run.length || !validReply(value)) return
  for (let k = 0; k < lines.length; k++) {
    const line = lines[k].trim()
    if (!line || line === run[k] || line.length > run[k].length * 5 + 18 || /^([0-9]+[.、)]|\[[0-9]+\])\s/.test(line)) continue
    if (chinese(target) && (!/[\u3400-\u9fff]/.test(line) || /[\u3041-\u3096\u30a1-\u30fa\uac00-\ud7af]/.test(line))) continue
    known.set(run[k],line)
  }
}
