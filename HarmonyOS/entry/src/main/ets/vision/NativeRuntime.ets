// Never import this module on the entry path. Only ModelStore loads it after SHA-256 verification.
import engine from 'libnhshelf.so'

export class NativeRuntime {
  async translate(path: string, target: string, text: string): Promise<string> {
    return await engine.translate(path, target, text)
  }
  cancel(): void { engine.cancel() }
  async release(): Promise<void> { await engine.release() }
}
