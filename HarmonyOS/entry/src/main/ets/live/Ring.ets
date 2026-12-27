@Builder
export function roundProgress(page:number,count:number,diameter:number,ink:ResourceColor,track:ResourceColor,
  tint:ResourceColor) {
  Stack() {
    Progress({value:page,total:Math.max(1,count),type:ProgressType.Ring})
      .width(diameter).height(diameter).color(tint).backgroundColor(track)
      .style({strokeWidth:Math.max(5,diameter * 0.075),enableSmoothEffect:false})
    Text(Math.floor(100 * page / Math.max(count,1)) + '%').fontSize(diameter * 0.235)
      .fontWeight(FontWeight.Bold).fontColor(ink).maxLines(1)
      .constraintSize({maxWidth:diameter * 0.73}).minFontSize(diameter * 0.165).maxFontSize(diameter * 0.235)
  }.width(diameter).height(diameter).accessibilityGroup(true)
    .accessibilityText('阅读进度百分之' + Math.floor(100 * page / Math.max(count,1)))
}
