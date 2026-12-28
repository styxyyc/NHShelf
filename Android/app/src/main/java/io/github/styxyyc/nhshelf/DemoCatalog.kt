package io.github.styxyyc.nhshelf

/** The iPhone demo's twelve portfolios and the four-page short. No remote fallback. */
internal object DemoCatalog {
    private val titles = listOf("潮汐来信","赤色轨道","林间回响","夜行列车","柠檬与猫","春尽时",
        "蓝色海岸","夜色电台","铁与麦浪","北境来客","浮光","街角的夏天")
    private val authors = listOf("潮汐社","椿工作室","青叶","夜航","森田","墨川")
    private val topics = listOf("远行","科幻","自然","都市","日常","奇想")
    private fun tags(n: Int): List<SiteTag> = buildList {
        val a = n % 6
        val g = n % 3
        add(SiteTag(165194,"language","无字"))
        add(SiteTag(100+a,"artist",authors[a]))
        add(SiteTag(400+g,"group",listOf("海岸编辑部","星图社","山野绘本社")[g]))
        add(SiteTag(200+a,"tag",topics[a]))
        add(SiteTag(500+g,"tag",listOf("风景","冒险","四季")[g]))
        add(if(n==0) SiteTag(301,"category","短篇") else SiteTag(302,"category","画集"))
        if (n == 4 || n == 10) {
            add(SiteTag(601,"parody","柠檬日记"))
            add(SiteTag(701,"character","橘子"))
        }
    }

    val all = titles.mapIndexed { n, title ->
        Book("demo-$n", title, if (n == 0) 4 else 6 + n % 7, authors[n % 6],
            info = Info(favorites = 1480 + (n * 337 % 2400))).withTags(tags(n).map { it.value })
    }
    val directory = titles.indices.flatMap(::tags).distinctBy { it.id }

    fun card(id: String) = all.firstOrNull { it.id == id }
    fun initial(now: Long) = listOf(
        all[5].copy(notes=Notes(favorite=true)),
        all[3].copy(notes=Notes(favorite=true)).visit(4,now-3600_000),
        all[0].visit(2,now)
    )
    fun image(id: String, pageIndex: Int): Int {
        val n = all.indexOfFirst { it.id == id }
        require(n >= 0 && pageIndex in 0 until all[n].count)
        return if(n == 0 && pageIndex > 0) 11 + pageIndex else (n + pageIndex * 5) % 12
    }

    fun listing(feed:Feed, phrase:String):Listing {
        val rows=when(feed) {
            Feed.Latest -> all.drop(1) + all.first()
            Feed.Hot, Feed.All -> all.sortedByDescending { it.info.favorites }
            Feed.Search -> all.filter { it.matches(phrase) }
            Feed.Day -> all.reversed()
            Feed.Week -> all
            Feed.Month -> listOf(4,9,2,7,6,8,3,10,11,0,1,5).map { all[it] }
            Feed.Tag -> all.filter { book -> directory.any { it.id.toString()==phrase && it.value in book.info.tags } }
            else -> emptyList()
        }
        val ranks = if(feed.ranked) rows.mapIndexed { i,b -> b.id to i+1 }.toMap() else emptyMap()
        return Listing(rows,1,1,ranks)
    }
}
