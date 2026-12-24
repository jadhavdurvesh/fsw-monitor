package com.fsw.monitor.core

class Settings {
    var autoSave = true
    var alarmsEnabled = true
    var wifiEnabled = true       // built-in WiFi receiver
    var wifiPort = 5000
    var maxT1 = 0.0              // 0 = alarm off
    var maxT2 = 0.0
    var maxForce = 0.0
    var maxVib = 0.0
}

class SettingsStore(private val kv: KeyValueStore) {
    fun load(): Settings {
        val s = Settings()
        fun b(k: String, d: Boolean) = kv.get(k)?.toBooleanStrictOrNull() ?: d
        fun d(k: String, d: Double) = kv.get(k)?.toDoubleOrNull() ?: d
        s.autoSave = b("autoSave", true); s.alarmsEnabled = b("alarmsEnabled", true)
        s.wifiEnabled = b("wifiEnabled", true); s.wifiPort = kv.get("wifiPort")?.toIntOrNull() ?: 5000
        s.maxT1 = d("maxT1", 0.0); s.maxT2 = d("maxT2", 0.0); s.maxForce = d("maxForce", 0.0); s.maxVib = d("maxVib", 0.0)
        return s
    }

    fun save(s: Settings) {
        kv.put("autoSave", s.autoSave.toString()); kv.put("alarmsEnabled", s.alarmsEnabled.toString())
        kv.put("wifiEnabled", s.wifiEnabled.toString()); kv.put("wifiPort", s.wifiPort.toString())
        kv.put("maxT1", s.maxT1.toString()); kv.put("maxT2", s.maxT2.toString())
        kv.put("maxForce", s.maxForce.toString()); kv.put("maxVib", s.maxVib.toString())
    }
}
