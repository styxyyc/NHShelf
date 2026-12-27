// The only accepted GGUF is the published, pinned Q4_K_M file.
export const MODEL_NAME: string = 'Index-Translate-2B.Q4_K_M.gguf'
export const MODEL_BYTES: number = 1312164352
export const MODEL_SHA: string = '044b313d29342bd3b2c77cbb64023ca0d209bd9b3247763f9d162767ef2d746a'
export const MODEL_URL: string = 'https://modelscope.cn/models/IndexTeam/Index-Translate-2B-GGUF/resolve/master/' + MODEL_NAME

export interface InstallIO {
  inputSize(): Promise<number>
  free(): Promise<number>
  openPart(): Promise<void>
  read(data: ArrayBuffer): Promise<number>
  write(data: ArrayBuffer): Promise<number>
  closePart(): Promise<void>
  digest(): Promise<string>
  replace(): Promise<void>
  discard(): Promise<void>
}

export async function importPackage(io: InstallIO, valid: () => boolean, status: (percent: number) => void,
  bytes: number = MODEL_BYTES, digest: string = MODEL_SHA): Promise<void> {
  let started = false
  let committed = false
  try {
    if (await io.inputSize() !== bytes) throw new Error('size')
    if (await io.free() < bytes + 67108864) throw new Error('space')
    if (!valid()) throw new Error('cancel')
    started = true
    await io.openPart()
    const data = new ArrayBuffer(Math.min(bytes, 2097152))
    let copied = 0
    let last = -1
    while (copied < bytes) {
      if (!valid()) throw new Error('cancel')
      const n = await io.read(data)
      if (n <= 0 || n > data.byteLength || n + copied > bytes) throw new Error('size')
      let offset = 0
      while (offset < n) {
        const wrote = await io.write(offset === 0 && n === data.byteLength ? data : data.slice(offset, n))
        if (wrote <= 0 || wrote > n - offset) throw new Error('write')
        offset += wrote
      }
      copied += n
      const percent = Math.floor(100 * copied / bytes)
      if (percent !== last) status(percent)
      last = percent
    }
    await io.closePart()
    if (!valid()) throw new Error('cancel')
    if ((await io.digest()).toLowerCase() !== digest) throw new Error('digest')
    if (!valid()) throw new Error('cancel')
    // No cancellation window between authorization and the same-directory rename.
    await io.replace()
    committed = true
  } finally {
    if (started && !committed) await io.discard().catch(() => {})
  }
}
