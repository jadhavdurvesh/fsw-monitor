package com.fsw.monitor.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

/** Apple system colours. */
object Apple {
    val Blue = Color(0xFF0A84FF)
    val Green = Color(0xFF30D158)
    val Orange = Color(0xFFFF9F0A)
    val Red = Color(0xFFFF453A)
    val Purple = Color(0xFFBF5AF2)
    val Teal = Color(0xFF64D2FF)
    val Pink = Color(0xFFFF375F)
    val Yellow = Color(0xFFFFD60A)
    val Gray = Color(0xFF8E8E93)
}

@Composable
fun FswTheme(content: @Composable () -> Unit) {
    val dark = isSystemInDarkTheme()
    val scheme = if (dark) darkColorScheme(
        primary = Apple.Blue, onPrimary = Color.White,
        background = Color(0xFF000000), onBackground = Color.White,
        surface = Color(0xFF1C1C1E), onSurface = Color.White,
        surfaceVariant = Color(0xFF2C2C2E), onSurfaceVariant = Color(0xFF9A9AA0),
        outlineVariant = Color(0xFF38383A), surfaceContainer = Color(0xFF1C1C1E),
        secondaryContainer = Color(0xFF2C2C2E), onSecondaryContainer = Color.White,
    ) else lightColorScheme(
        primary = Apple.Blue, onPrimary = Color.White,
        background = Color(0xFFF2F2F7), onBackground = Color.Black,
        surface = Color.White, onSurface = Color.Black,
        surfaceVariant = Color(0xFFE5E5EA), onSurfaceVariant = Color(0xFF6C6C70),
        outlineVariant = Color(0xFFD1D1D6), surfaceContainer = Color(0xFFF9F9F9),
        secondaryContainer = Color(0xFFE5E5EA), onSecondaryContainer = Color.Black,
    )
    MaterialTheme(colorScheme = scheme, content = content)
}
