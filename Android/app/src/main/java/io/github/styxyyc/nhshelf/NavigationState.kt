package io.github.styxyyc.nhshelf
import androidx.compose.runtime.*
internal class NavigationState(private val model:ShelfModel) {
    var tab by mutableIntStateOf(model.value("lastTab",0..4))
    var section by mutableIntStateOf(model.value("shelfSection",0..5))
    var openImport by mutableStateOf<String?>(null)
    fun select(i:Int){tab=i;if(!model.privacy.options.privateMode)model.store("lastTab",i.toString())}
    fun shelf(i:Int){section=i;select(2);if(!model.privacy.options.privateMode)model.store("shelfSection",i.toString())}
}
