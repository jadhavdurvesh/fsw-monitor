package com.fsw.monitor.core

/** One calibrated measurement. NaN means the sensor had no valid value. */
class Sample {
    var timeMs = 0L
    var t = 0.0                       // seconds since START
    var t1 = Double.NaN; var dt1 = Double.NaN; var t2 = Double.NaN; var dt2 = Double.NaN
    var t3 = Double.NaN; var dt3 = Double.NaN; var t4 = Double.NaN; var dt4 = Double.NaN; var t5 = Double.NaN; var dt5 = Double.NaN
    var t6 = Double.NaN; var dt6 = Double.NaN
    var force = Double.NaN; var x = Double.NaN; var y = Double.NaN; var z = Double.NaN; var vib = Double.NaN
    var rawT1 = Double.NaN; var rawT2 = Double.NaN; var rawForce = Double.NaN   // before calibration
    var gradient = Double.NaN                                                    // T1 - T2
    var rate1 = Double.NaN; var rate2 = Double.NaN                               // degC per second
}

class ChannelStats {
    var n = 0
    var min = Double.NaN; var max = Double.NaN; var mean = Double.NaN
    var rms = Double.NaN; var std = Double.NaN; var peakAt = Double.NaN
}

data class RawTelemetry(
    val version: Int, val running: Int, val seq: Int, val elapsedMs: Long,
    val t1: Float, val dt1: Float, val t2: Float, val dt2: Float,
    val force: Float, val x: Float, val y: Float, val z: Float, val vib: Float,
    val t3: Float = Float.NaN, val dt3: Float = Float.NaN, val t4: Float = Float.NaN, val dt4: Float = Float.NaN,
    val t5: Float = Float.NaN, val dt5: Float = Float.NaN, val t6: Float = Float.NaN, val dt6: Float = Float.NaN,
)

data class DeviceStatus(
    val version: Int = 1, val running: Int = 0, val sensorMask: Int = 0, val wifi: Int = 0,
    val uptimeS: Long = 0, val mtu: Int = 0, val lastCmd: Int = 0, val lastResult: Int = 0,
)

enum class ConnState { Disconnected, Connecting, Connected, Reconnecting }
enum class Transport { None, Bluetooth, Wifi }
