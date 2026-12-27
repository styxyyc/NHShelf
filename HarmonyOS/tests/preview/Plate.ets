// Only in the isolated preview application. The QA book is built from real ArkUI frames.
@Entry
@ComponentV2
struct Plate {
  @Local n: number = 1

  @Builder
  label(text: string, x: number, y: number, w: number, h: number, size: number, dark: boolean = false) {
    Text(text).fontSize(size).fontWeight(FontWeight.Medium).lineHeight(size * 1.28).textAlign(TextAlign.Center)
      .width(w + '%').height(h + '%').position({x:x + '%',y:y + '%'})
      .fontColor(dark ? '#FFFFFF' : '#13151A').backgroundColor(dark ? '#171719' : '#FFFFFF')
      .border({width:1.6,color:'#141516',radius:6})
  }

  build() {
    Stack({alignContent:Alignment.TopStart}) {
      Image([$r('app.media.tide1'),$r('app.media.tide0'),$r('app.media.tide2'),$r('app.media.tide1')][this.n-1])
        .width('100%').height('100%').objectFit(ImageFit.Fill).autoResize(false)
      if (this.n === 1) {
        this.label('潮が引いたら、\n灯台へ行こう。',51,3,43,10,23)
        this.label('道が見える！',57,26,36,7.8,23)
        this.label('待って！',4,72,26,8,23,true)
        this.label('もうすぐだ。',61,88,35,7.5,22)
      } else if (this.n === 2) {
        this.label('A letter from the sea.',5,6,55,8,23,true)
        this.label('Do you know\nwho sent it?',57,49,38,11,23)
        this.label('Look at that light!',7,83,46,9,22)
      } else if (this.n === 3) {
        this.label('閱讀這本書',6,4,37,9,25)
        this.label('這是遠方的來信。',42,42,52,9,25,true)
        this.label('我們明天再見！',8,82,49,9,24)
      } else {
        this.label('바람이 불어요.',52,4,42,9,24)
        this.label('같이 가요!',57,26,36,8,24,true)
        this.label('明\n日\nの\n朝',8,28,10,20,23)
      }
    }.width('100%').height('100%').backgroundColor(Color.White)
      .onAreaChange((_,area) => { this.n = Math.max(1,Math.min(4,Math.round(Number(area.width)) - 499)) })
  }
}
