import { Caption, lettering } from './Lettering'
import { PageText } from './Workflow'

// Placed inside the page stack, before the reader applies pan, turn, dimming and zoom.
@ComponentV2
export struct LetteringView {
  @Require @Param page: PageText
  @Local w: number = 0
  @Local h: number = 0

  @Computed
  get labels(): Caption[] {
    if (!this.page.scan) return []
    return lettering(this.page.scan, this.page.replies, this.w, this.h)
  }

  build() {
    Stack({alignContent:Alignment.TopStart}) {
      ForEach(this.labels, (c: Caption) => {
        Text(c.value).fontWeight(FontWeight.Medium).textAlign(TextAlign.Center)
          .fontColor(c.dark ? '#FCFCFC' : '#19191C').backgroundColor(c.dark ? '#171719' : '#FFFFFF')
          .wordBreak(WordBreak.BREAK_ALL)
          .minFontSize('2vp').maxFontSize(Math.min(26, c.rect.h * 0.83) + 'vp').fontSize('13vp')
          .heightAdaptivePolicy(TextHeightAdaptivePolicy.LAYOUT_CONSTRAINT_FIRST)
          .maxLines(Math.max(1, Math.floor(c.rect.h / 2))).padding({left:1,right:1})
          .width(c.rect.w).height(c.rect.h).borderRadius(c.radius).clip(true)
          .position({x:c.rect.x, y:c.rect.y}).hitTestBehavior(HitTestMode.None)
      }, (c: Caption) => c.index + '/' + c.rect.x + '/' + c.rect.y + '/' + c.rect.w + '/' + c.rect.h +
        '/' + c.dark + '/' + c.value)
    }.width('100%').height('100%').clip(true)
      .hitTestBehavior(HitTestMode.None)
      .onAreaChange((_, area) => {
        this.w = Number(area.width)
        this.h = Number(area.height)
      })
  }
}
