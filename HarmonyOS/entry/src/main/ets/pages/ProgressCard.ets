import { roundProgress } from '../live/Ring'
import { durationText } from '../live/Presentation'

@Entry
@Component
struct ProgressCard {
  @LocalStorageProp('page') page: number = 1
  @LocalStorageProp('count') count: number = 1
  @LocalStorageProp('seconds') elapsed: number = 0
  @LocalStorageProp('dark') dark: boolean = false
  @LocalStorageProp('ink') ink: string = ''

  build() {
    Row({space:16}) {
      roundProgress(this.page,this.count,64,this.ink || (this.dark ? '#FFFFFF' : '#232026'),
        this.dark ? '#33FFFFFF' : '#15000000',this.dark ? '#FF746D' : '#ED2B50')
      Column({space:6}) {
        Text('第 ' + this.page + ' / ' + this.count + ' 页').fontSize(16).fontWeight(FontWeight.Bold)
          .fontColor(this.ink || (this.dark ? '#FFFFFF' : '#232026')).maxLines(1)
        Text('剩余 ' + (this.count - this.page) + ' 页   ·   ' + durationText(this.elapsed)).fontSize(12).opacity(0.75)
          .fontColor(this.ink || (this.dark ? '#FFFFFF' : '#232026')).maxLines(1)
          .textOverflow({overflow:TextOverflow.Ellipsis})
      }.layoutWeight(1).alignItems(HorizontalAlign.Start)
    }.width('100%').height(76).padding({left:8,right:8})
  }
}
