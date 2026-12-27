import { QueueItem, localDay, Book, Page, Tag, editRecord } from '../core/Models'
import { ReadingSession } from '../core/Reading'
import { LibraryModel } from '../state/LibraryModel'

export function loadSample(vm:LibraryModel,mode:string): void {
  const items:Book[] = []
  const titles = ['潮汐来信','赤色轨道','林间回响','夜行列车','柠檬与猫','春尽时','蓝色海岸','夜色电台',
    '铁与麦浪','北境来客','浮光','街角的夏天']
  const credits = ['潮汐社','椿工作室','青叶','夜航','森田','墨川']
  const topics = ['远行','科幻','自然','都市','日常','奇想']
  const visual = ['Discover','Shelf','Explore'].includes(mode)
  for (let i=0;i<titles.length;i++) {
    const book = new Book()
    book.id = 'local-demo-' + i
    book.title = titles[i]
    book.count = visual ? (i === 0 ? 4 : 6+i%7) : (i === 0 ? 100 : 16 + i * 6)
    book.tags = [new Tag(100+i%6,'artist',credits[i%6]),new Tag(165194,'language','textless'),
      new Tag(200+i%6,'tag',topics[i%6]),new Tag(300+i%3,'tag',['风景','冒险','四季'][i%3])]
    book.tagIds = book.tags.map((t:Tag) => t.id)
    book.added = Date.now() - i * 1000000
    book.sourceId = i
    const r = editRecord(vm.shelf,book)
    r.favorite = i === 5 || i === 3
    if (visual && i === 3) {
      r.page = 4
      r.lastRead = Date.now()-15000
    }
    if (i === 0) {
      r.seconds = 1550
      r.page = visual ? 2 : 68
      r.lastRead = Date.now()
      r.marks = visual ? [2] : [3,29,68]
    }
    items.push(book)
  }
  const pages:Page[] = []
  for (let j=1;j<=100;j++) pages.push(new Page('fixture'+j,832,1200))
  vm.shelf.settings.reader.preload = 0
  vm.shelf.settings.readWindow = 2
  vm.shelf.settings.reader.hideOnOpen = false
  vm.section = 3
  vm.activeTab = mode === 'Discover' ? 0 : mode === 'Me' ? 4 : mode === 'Download' ? 3 : mode === 'Explore' ? 1 : 2
  if (mode === 'Explore') {
    const deck = vm.shelf.explore.queues[0].current
    deck.day = localDay()
    deck.batch = 1
    deck.index = 1
    deck.cards = items.map((b:Book) => {
      const item = new QueueItem()
      item.id = b.id
      item.reason = '常看的题材 · ' + b.tags[2].name + '  /  日榜前列'
      return item
    })
    vm.shelf.settings.preloadExplore = false
  }
  vm.web.latest.items = items.slice(1)
  vm.web.latest.pages = 1
  vm.web.latest.page = 1
  vm.update()
  if (mode === 'Detail') {
    vm.navigate('detail')
    vm.selected = items[0]
    vm.selectedPages = pages
  }
  if (['Panel','Reader','Temporary'].includes(mode)) {
    vm.pages = pages
    vm.reader = new ReadingSession(vm.shelf,items[0],mode === 'Temporary' ? 5 : 68,mode === 'Temporary')
    if (mode === 'Panel') vm.filter = 'qa-panel'
  }
  if (mode.startsWith('Letters')) {
    vm.filter = 'qa-letters'
    const n = mode === 'LettersManual' ? 1 : Number(mode.slice(7)) || 1
    const b = items[0]
    b.title = '潮汐来信'
    b.count = 4
    b.tags = [b.tags[0]]
    const r = editRecord(vm.shelf,b)
    r.page = n
    r.marks = []
    r.groupFrom = 1
    vm.shelf.settings.reader.autoTranslate = mode !== 'LettersManual'
    vm.shelf.settings.reader.layout = mode === 'LettersStrip' ? 3 : 0
    if (mode === 'LettersStrip') vm.shelf.settings.reader.autoTranslate = true
    const sample: Page[] = []
    for (let i=0;i<4;i++) sample.push(new Page('fixture'+(i+1),1000+i*2,1500+i*3))
    vm.pages = sample
    vm.reader = new ReadingSession(vm.shelf,b,n,false)
  }
  vm.booted = true
}
