package io.github.styxyyc.nhshelf

import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics

internal fun Modifier.actionLabel(text: String) = semantics { contentDescription = text }
