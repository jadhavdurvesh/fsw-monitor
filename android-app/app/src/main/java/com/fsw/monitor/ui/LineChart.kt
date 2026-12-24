package com.fsw.monitor.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.TextMeasurer
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.drawText
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.fsw.monitor.core.Analysis
import com.fsw.monitor.core.Sample
import kotlin.math.ceil
import kotlin.math.floor
import kotlin.math.log10
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow

class ChartSeries(val name: String, val color: Color, val fill: Boolean = false, val selector: (Sample) -> Double)

private fun niceStep(range: Double, target: Int): Double {
    if (range <= 0 || !range.isFinite()) return 1.0
    val raw = range / target
    val mag = 10.0.pow(floor(log10(raw)))
    val n = raw / mag
    return (if (n < 1.5) 1.0 else if (n < 3) 2.0 else if (n < 7) 5.0 else 10.0) * mag
}

/**
 * Time-series chart drawn on a Canvas. Reads the shared sample list directly, so [tick] must change
 * whenever new data arrives (the screens pass vm.tick). Compact = axis-less sparkline.
 * Touch and hold on a full chart to see the values at that moment.
 */
@Composable
fun LineChart(
    source: List<Sample>, series: List<ChartSeries>, tick: Int, modifier: Modifier = Modifier,
    windowSeconds: Double = 60.0, compact: Boolean = false, unit: String = "", decimals: Int = 1,
    frozenEnd: Double? = null,
) {
    val tm = rememberTextMeasurer()
    var hoverX by remember { mutableStateOf<Float?>(null) }
    val dark = isSystemInDarkTheme()
    val textC = if (dark) Color(0xA0FFFFFF) else Color(0x99000000)
    val gridC = if (dark) Color(0x1FFFFFFF) else Color(0x1A000000)
    val ringC = if (dark) Color(0xFF1C1C1E) else Color.White
    val tipBg = if (dark) Color(0xF02C2C2E) else Color(0xF5FFFFFF)
    val tipFg = if (dark) Color.White else Color.Black

    Box(modifier) {
        Canvas(
            Modifier.fillMaxSize().pointerInput(compact) {
                if (compact) return@pointerInput
                // look at touches without consuming them, so the page can still scroll
                awaitEachGesture {
                    while (true) {
                        val e = awaitPointerEvent(PointerEventPass.Initial)
                        val c = e.changes.firstOrNull()
                        hoverX = if (c != null && c.pressed) c.position.x else null
                        if (c == null || !c.pressed) break
                    }
                }
            },
        ) {
            if (tick < 0) return@Canvas      // reading tick makes this redraw when the data changes
            drawChart(tm, source, series, windowSeconds, compact, unit, decimals, frozenEnd, hoverX, textC, gridC, ringC, tipBg, tipFg)
        }
    }
}

private fun DrawScope.label(tm: TextMeasurer, text: String, x: Float, yCenter: Float, color: Color, align: Int, size: TextUnit = 11.sp) {
    val layout = tm.measure(text, style = TextStyle(fontSize = size, color = color))
    val w = layout.size.width.toFloat()
    val px = when (align) { 0 -> x; 1 -> x - w / 2f; else -> x - w }
    drawText(layout, topLeft = Offset(px, yCenter - layout.size.height / 2f))
}

private fun DrawScope.drawChart(
    tm: TextMeasurer, source: List<Sample>, series: List<ChartSeries>, windowSeconds: Double,
    compact: Boolean, unit: String, decimals: Int, frozenEnd: Double?, hoverX: Float?,
    textC: Color, gridC: Color, ringC: Color, tipBg: Color, tipFg: Color,
) {
    val w = size.width
    val h = size.height
    if (w < 12f || h < 12f) return
    val left = if (compact) 2.dp.toPx() else 44.dp.toPx()
    val right = if (compact) 8.dp.toPx() else 12.dp.toPx()
    val top = if (compact) 8.dp.toPx() else if (series.isNotEmpty()) 28.dp.toPx() else 8.dp.toPx()
    val bottom = if (compact) 6.dp.toPx() else 24.dp.toPx()
    val pw = max(10f, w - left - right)
    val ph = max(10f, h - top - bottom)

    if (source.isEmpty() || series.isEmpty()) {
        if (!compact) label(tm, "Waiting for data…", w / 2f, h / 2f, textC, 1, 13.sp)
        return
    }

    // ---- x range
    val tEnd0 = frozenEnd ?: source[source.size - 1].t
    val tStart = if (windowSeconds > 0) tEnd0 - windowSeconds else source[0].t
    var tEnd = tEnd0
    if (windowSeconds <= 0 && tEnd - tStart < 10) tEnd = tStart + 10
    val span = tEnd - tStart
    val i0 = Analysis.lowerBound(source, tStart)
    val i1 = min(source.size - 1, Analysis.lowerBound(source, tEnd + 1e-9) - 1)
    if (i0 > i1) return

    // ---- y range
    var ymin = Double.MAX_VALUE
    var ymax = -Double.MAX_VALUE
    for (s in series) for (i in i0..i1) {
        val v = s.selector(source[i])
        if (!v.isFinite()) continue
        if (v < ymin) ymin = v
        if (v > ymax) ymax = v
    }
    if (ymin > ymax) return
    if (ymax - ymin < 1e-9) { ymin -= 1.0; ymax += 1.0 }
    val pad = (ymax - ymin) * 0.12
    var lo = ymin - pad
    var hi = ymax + pad
    if (ymin >= 0 && ymin <= 0.4 * ymax) lo = 0.0
    val step = niceStep(hi - lo, if (compact) 3 else 5)
    if (!compact) { lo = floor(lo / step) * step; hi = ceil(hi / step) * step }

    fun xOf(t: Double) = (left + (t - tStart) / span * pw).toFloat()
    fun yOf(v: Double) = (top + (1 - (v - lo) / (hi - lo)) * ph).toFloat()
    val baseY = top + ph

    // ---- grid and labels
    if (!compact) {
        val d = if (step >= 1) 0 else if (step >= 0.1) 1 else 2
        var v = lo
        while (v <= hi + step * 0.01) {
            val y = yOf(v)
            drawLine(gridC, Offset(left, y), Offset(left + pw, y), 1f)
            label(tm, fmt(v, d), left - 6.dp.toPx(), y, textC, 2)
            v += step
        }
        val ts = niceStep(span, 5)
        var t = ceil(tStart / ts) * ts
        while (t <= tEnd + 1e-9) {
            val x = xOf(t)
            if (x >= left - 1 && x <= left + pw + 1) label(tm, timeText(t), x, h - bottom + 13.dp.toPx(), textC, 1)
            t += ts
        }
    }

    // ---- series
    val stride = max(1, (i1 - i0 + 1) / max(1, (pw * 1.5f).toInt()))
    for (s in series) {
        val line = Path()
        var open = false
        var any = false
        fun point(i: Int) {
            val v = s.selector(source[i])
            if (!v.isFinite()) { open = false; return }
            val x = xOf(source[i].t); val y = yOf(v)
            if (!open) { line.moveTo(x, y); open = true } else line.lineTo(x, y)
            any = true
        }
        var i = i0
        while (i <= i1) { point(i); i += stride }
        if ((i1 - i0) % stride != 0) point(i1)

        if (s.fill && any) {
            val area = Path()
            var started = false
            var lastX = 0f
            var j = i0
            while (j <= i1) {
                val v = s.selector(source[j])
                if (v.isFinite()) {
                    val x = xOf(source[j].t)
                    if (!started) { area.moveTo(x, baseY); started = true }
                    area.lineTo(x, yOf(v)); lastX = x
                }
                j += stride
            }
            if (started) {
                area.lineTo(lastX, baseY); area.close()
                drawPath(area, Brush.verticalGradient(listOf(s.color.copy(alpha = 0.32f), s.color.copy(alpha = 0f)), startY = top, endY = baseY))
            }
        }
        if (any) drawPath(line, s.color, style = Stroke(width = 2.2.dp.toPx(), cap = StrokeCap.Round, join = StrokeJoin.Round))

        // marker on the latest value
        for (k in i1 downTo i0) {
            val v = s.selector(source[k])
            if (!v.isFinite()) continue
            val c = Offset(xOf(source[k].t), yOf(v))
            drawCircle(ringC, 5.dp.toPx(), c)
            drawCircle(s.color, 3.5.dp.toPx(), c)
            break
        }
    }

    // ---- legend
    if (!compact) {
        var lx = left
        for (s in series) {
            drawCircle(s.color, 4.dp.toPx(), Offset(lx + 4.dp.toPx(), 13.dp.toPx()))
            label(tm, s.name, lx + 12.dp.toPx(), 13.dp.toPx(), textC, 0)
            val tw = tm.measure(s.name, style = TextStyle(fontSize = 11.sp)).size.width
            lx += 12.dp.toPx() + tw + 16.dp.toPx()
        }
    }

    // ---- touch cursor + tooltip
    if (!compact && hoverX != null && hoverX >= left && hoverX <= left + pw) {
        val tHover = tStart + (hoverX - left) / pw * span
        var k = Analysis.lowerBound(source, tHover)
        if (k >= source.size) k = source.size - 1
        if (k > i0 && Math.abs(source[k - 1].t - tHover) < Math.abs(source[k].t - tHover)) k--
        k = k.coerceIn(i0, i1)
        val smp = source[k]
        val cx = xOf(smp.t)
        drawLine(textC.copy(alpha = 0.4f), Offset(cx, top), Offset(cx, baseY), 1f)

        val lines = ArrayList<String>()
        lines.add(timeText(smp.t))
        for (s in series) {
            val v = s.selector(smp)
            if (v.isFinite()) {
                drawCircle(ringC, 4.5.dp.toPx(), Offset(cx, yOf(v)))
                drawCircle(s.color, 3.2.dp.toPx(), Offset(cx, yOf(v)))
            }
            lines.add("${s.name}  ${if (v.isFinite()) fmt(v, decimals) else "—"} $unit".trimEnd())
        }
        var tw = 0f
        for (l in lines) tw = max(tw, tm.measure(l, style = TextStyle(fontSize = 11.sp)).size.width.toFloat())
        val bw = tw + 22.dp.toPx()
        val lh = 17.dp.toPx()
        val bh = lines.size * lh + 12.dp.toPx()
        var bx = cx + 12.dp.toPx()
        if (bx + bw > w - 4.dp.toPx()) bx = cx - 12.dp.toPx() - bw
        val by = top + 4.dp.toPx()
        drawRoundRect(tipBg, Offset(bx, by), Size(bw, bh), CornerRadius(9.dp.toPx()))
        drawRoundRect(gridC, Offset(bx, by), Size(bw, bh), CornerRadius(9.dp.toPx()), style = Stroke(1f))
        for ((n, l) in lines.withIndex())
            label(tm, l, bx + 11.dp.toPx(), by + 6.dp.toPx() + lh * n + lh / 2f, if (n == 0) textC else tipFg, 0)
    }
}
