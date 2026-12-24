package com.fsw.monitor.core

/**
 * Reads one flat JSON object like {"a":1.5,"b":null,"c":"text"} into a map.
 * Numbers become Double, null stays null, nested objects/arrays are skipped.
 * Returns null if the text is not valid. (Enough for what the ESP32 sends.)
 */
object MiniJson {
    fun parseFlat(text: String): Map<String, Any?>? {
        val p = Parser(text)
        return try { p.obj() } catch (_: Exception) { null }
    }

    private class Parser(val s: String) {
        var i = 0
        fun ws() { while (i < s.length && s[i].isWhitespace()) i++ }
        fun expect(c: Char) { ws(); if (i >= s.length || s[i] != c) throw IllegalStateException("expected $c"); i++ }

        fun obj(): Map<String, Any?> {
            val m = LinkedHashMap<String, Any?>()
            expect('{'); ws()
            if (i < s.length && s[i] == '}') { i++; return m }
            while (true) {
                ws(); val k = str(); expect(':'); m[k] = value(); ws()
                if (i < s.length && s[i] == ',') { i++; continue }
                expect('}'); break
            }
            ws()
            if (i != s.length) throw IllegalStateException("trailing text")
            return m
        }

        fun str(): String {
            ws(); if (i >= s.length || s[i] != '"') throw IllegalStateException("expected string")
            i++
            val sb = StringBuilder()
            while (i < s.length && s[i] != '"') {
                var c = s[i++]
                if (c == '\\') {
                    c = s[i++]
                    when (c) {
                        'n' -> sb.append('\n'); 't' -> sb.append('\t'); 'r' -> sb.append('\r')
                        'u' -> { sb.append(s.substring(i, i + 4).toInt(16).toChar()); i += 4 }
                        else -> sb.append(c)
                    }
                } else sb.append(c)
            }
            if (i >= s.length) throw IllegalStateException("unterminated string")
            i++
            return sb.toString()
        }

        fun value(): Any? {
            ws()
            if (i >= s.length) throw IllegalStateException("eof")
            return when (val c = s[i]) {
                '"' -> str()
                '{', '[' -> { skipBalanced(); null }
                't' -> { lit("true"); true }
                'f' -> { lit("false"); false }
                'n' -> { lit("null"); null }
                else -> {
                    if (c == '-' || c.isDigit()) {
                        val st = i
                        while (i < s.length && (s[i].isDigit() || s[i] in "+-.eE")) i++
                        s.substring(st, i).toDouble()
                    } else throw IllegalStateException("bad value")
                }
            }
        }

        fun lit(w: String) { if (!s.startsWith(w, i)) throw IllegalStateException("bad literal"); i += w.length }

        fun skipBalanced() {
            var depth = 0
            var inStr = false
            while (i < s.length) {
                val c = s[i++]
                if (inStr) { if (c == '\\') i++ else if (c == '"') inStr = false }
                else when (c) { '"' -> inStr = true; '{', '[' -> depth++; '}', ']' -> { depth--; if (depth == 0) return } }
            }
            throw IllegalStateException("unbalanced")
        }
    }
}
