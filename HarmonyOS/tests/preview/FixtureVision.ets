// Replays measurements from tools/TestNative.ps1, only in the offline SDK preview copy.
import { Line, Box, Scan } from '../vision/Lettering'
import type { VisionIO } from '../vision/Workflow'

export class FixtureVision implements VisionIO {
  private answers: Map<string,string> = new Map<string,string>()

  private block(text: string, output: string, x: number, y: number, w: number, h: number,
    vertical: boolean, dark: boolean): Line {
    this.answers.set(text,output)
    return new Line(text,new Box(x,y,w,h),vertical,dark)
  }

  async scan(n: number, active: () => boolean, embedded: boolean): Promise<Scan> {
    if (!active()) throw new Error('cancelled')
    let scan = new Scan(1,1,[])
    // PLATE_DATA
    scan.embedded = true
    return scan
  }

  available(): boolean { return true }
  async translate(target: string, text: string, active: () => boolean): Promise<string> {
    if (!active()) throw new Error('cancelled')
    if (target !== 'zh') throw new Error('model')
    return this.answers.get(text) ?? text
  }

  async convert(target: string, text: string, active: () => boolean): Promise<string> {
    return await this.translate(target,text,active)
  }
  release(): void {}
  interrupt(): void {}
}
