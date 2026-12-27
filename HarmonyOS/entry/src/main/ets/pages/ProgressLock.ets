import { roundProgress } from '../live/Ring'
import { durationText } from '../live/Presentation'

@Entry
@Component
struct ProgressLock {
  @LocalStorageProp('book') title: string = ''
  @LocalStorageProp('credit') credit: string = ''
  @LocalStorageProp('page') page: number = 1
  @LocalStorageProp('count') count: number = 1
  @LocalStorageProp('seconds') elapsed: number = 0

  @Builder
  stat(value:string,label:string) {
    Column({space:6}) {
      Text(value).fontSize(17).minFontSize(12).maxFontSize(17).fontColor('#FFFFFF').fontWeight(FontWeight.Medium)
        .maxLines(1)
      Text(label).fontSize(12).fontColor('#BFFFFFFF')
    }.layoutWeight(1)
  }

  build() {
    Column() {
      Column({space:18}) {
        Column({space:5}) {
          Text(this.title || '阅读进度').fontSize(19).fontWeight(FontWeight.Bold).fontColor('#FFFFFF')
            .maxLines(2).textOverflow({overflow:TextOverflow.Ellipsis}).textAlign(TextAlign.Center)
          if (this.credit) {
            Text(this.credit).fontSize(13).fontColor('#DFFFFFFF').maxLines(1).textOverflow({overflow:TextOverflow.Ellipsis})
          }
        }.width('90%')
        roundProgress(this.page,this.count,158,'#FFFFFF','#28FFFFFF','#FF716D')
        Text('第 ' + this.page + ' / ' + this.count + ' 页').fontSize(21).fontWeight(FontWeight.Bold)
          .fontColor('#FFFFFF').maxLines(1)
        Row({space:10}) {
          this.stat((this.count - this.page) + ' 页','剩余页数')
          Divider().vertical(true).height(32).color('#35FFFFFF')
          this.stat(durationText(this.elapsed),'累计阅读')
        }.width('100%').height(54)
      }.padding({top:22,bottom:19,left:14,right:14}).borderRadius(34).width('100%')
        .constraintSize({maxWidth:380}).linearGradient({angle:156,colors:[['#FF412735',0],['#FA15151B',0.7]]})
    }.justifyContent(FlexAlign.Center).width('100%').height('100%').padding(14)
  }
}
