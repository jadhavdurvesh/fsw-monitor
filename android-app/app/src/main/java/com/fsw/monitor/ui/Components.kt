package com.fsw.monitor.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.fsw.monitor.core.Level
import com.fsw.monitor.core.Sample
import java.util.Locale

fun fmt(v: Double, d: Int = 1): String = if (v.isFinite()) String.format(Locale.ROOT, "%.${d}f", v) else "—"
fun signed(v: Double, d: Int = 1): String = if (v.isFinite()) String.format(Locale.ROOT, "%+.${d}f", v) else "—"

fun timeText(seconds: Double): String {
    if (!seconds.isFinite()) return "—"
    val s = seconds.coerceAtLeast(0.0).toLong()
    val h = s / 3600; val m = (s % 3600) / 60; val sec = s % 60
    return if (h > 0) String.format(Locale.ROOT, "%d:%02d:%02d", h, m, sec) else String.format(Locale.ROOT, "%d:%02d", m, sec)
}

fun Level.color(): Color = when (this) {
    Level.GREEN -> Apple.Green
    Level.ORANGE -> Apple.Orange
    Level.RED -> Apple.Red
    Level.BLUE -> Apple.Blue
    Level.GRAY -> Apple.Gray
}

/** Frosted-style card: soft fill, hairline border, big corner radius. */
@Composable
fun AppCard(modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) {
    Surface(
        modifier = modifier,
        shape = RoundedCornerShape(20.dp),
        color = MaterialTheme.colorScheme.surface,
        border = BorderStroke(0.5.dp, MaterialTheme.colorScheme.outlineVariant),
    ) { Column(Modifier.padding(16.dp), content = content) }
}

@Composable
fun CardTitle(text: String, modifier: Modifier = Modifier) {
    Text(
        text.uppercase(Locale.ROOT), modifier = modifier,
        fontSize = 11.sp, fontWeight = FontWeight.SemiBold, letterSpacing = 0.6.sp,
        color = MaterialTheme.colorScheme.onSurfaceVariant,
    )
}

@Composable
fun ScreenHeader(title: String, subtitle: String = "") {
    Column(Modifier.padding(top = 8.dp)) {
        Text(title, fontSize = 34.sp, fontWeight = FontWeight.Bold)
        if (subtitle.isNotEmpty())
            Text(subtitle, fontSize = 14.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

@Composable
fun Dot(color: Color, size: Dp = 8.dp) {
    Box(Modifier.size(size).clip(CircleShape).background(color))
}

@Composable
fun Pill(text: String, dot: Color) {
    Row(
        Modifier.clip(RoundedCornerShape(10.dp)).background(MaterialTheme.colorScheme.surface).padding(horizontal = 9.dp, vertical = 5.dp),
        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Dot(dot, 7.dp)
        Text(text, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
    }
}

@Composable
fun Banner(title: String, message: String, color: Color) {
    AppCard(Modifier.fillMaxWidth()) {
        Row(verticalAlignment = Alignment.Top, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            Dot(color, 10.dp)
            Column {
                Text(title, fontWeight = FontWeight.SemiBold)
                Text(message, fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

@Composable
fun MetricCard(
    modifier: Modifier, title: String, unit: String, accent: Color, value: String, sub: String,
    source: List<Sample>, series: List<ChartSeries>, tick: Int,
) {
    AppCard(modifier) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(7.dp)) {
            Dot(accent, 8.dp)
            CardTitle(title)
        }
        Row(verticalAlignment = Alignment.Bottom, horizontalArrangement = Arrangement.spacedBy(4.dp), modifier = Modifier.padding(top = 4.dp)) {
            Text(value, fontSize = 34.sp, fontWeight = FontWeight.Light)
            Text(unit, fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(bottom = 6.dp))
        }
        Text(sub.ifEmpty { " " }, fontSize = 11.sp, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
        Spacer(Modifier.height(6.dp))
        LineChart(source, series, tick, Modifier.fillMaxWidth().height(54.dp), windowSeconds = 60.0, compact = true, unit = unit)
    }
}
