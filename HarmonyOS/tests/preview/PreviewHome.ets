import { ProgressCard } from './ProgressCard'
import { ProgressLock } from './ProgressLock'

@Entry
@Component
struct PreviewHome {
  @State dark: boolean = false

  @Builder
  label(text:string, hint:string) {
    Row() {
      Text(text).fontColor('#503F44').fontSize(14).fontWeight(FontWeight.Bold).layoutWeight(1)
      Text(hint).fontColor('#75686C').fontSize(12).maxLines(1)
    }.width('100%').padding({left:4,right:4})
  }

  @Builder
  sample() {
    Column({space:10}) {
      Row({space:13}) {
        Stack() {
          Image($r('app.media.coral_base')).width(38).height(38)
          Image($r('app.media.mark_classic')).width(38).height(38)
        }.borderRadius(12).clip(true)
        Column({space:4}) {
          Text('海岸记事 · 潮汐来信').fontSize(17).maxLines(1).fontColor('#211D20').fontWeight(FontWeight.Bold)
            .textOverflow({overflow:TextOverflow.Ellipsis})
          Text('青岸  ·  中文').fontSize(13).fontColor('#6C6367')
        }.layoutWeight(1).alignItems(HorizontalAlign.Start)
        Image($r('app.media.tide')).objectFit(ImageFit.Cover).width(45).height(60).borderRadius(8)
      }.width('100%')
      Divider().color('#10000000')
      ProgressCard({page:68,count:100,elapsed:1550,dark:false})
    }.width('100%').padding({left:19,right:19,top:13,bottom:11}).borderRadius(27)
      .backgroundColor('#FFFFFF').shadow({radius:22,offsetY:6,color:'#15552932'})
  }

  build() {
    Column() {
      Row({space:8}) {
        Circle().width(10).height(10).fill('#ED2B50')
        Text('NHshelf').fontSize(16).fontColor('#302326').fontWeight(FontWeight.Bold)
        Blank()
        Text('实况窗预览').fontSize(13).fontColor('#795D67')
      }.height(50).width('100%').padding({left:4,right:4})
      Column({space:10}) {
        this.label('展开卡片','解锁后轻点胶囊')
        this.sample()
      }.width('100%').margin({top:14})
      Column({space:0}) {
        this.label('锁屏沉浸态','长按实况窗')
        ProgressLock({page:68,count:100,elapsed:1550,title:'海岸记事 · 潮汐来信',credit:'青岸  ·  中文'})
          .height(407).width('100%')
      }.width('100%').margin({top:28})
      Text('ArkUI 预览器渲染  ·  测试数据与模拟系统外框').fontSize(11).fontColor('#806B71')
        .margin({top:3})
    }.width('100%').height('100%').padding({left:18,right:18,top:10})
      .linearGradient({angle:155,colors:[['#FDEFEA',0],['#F5F1F1',0.44],['#E9DFE6',1]]})
  }
}
