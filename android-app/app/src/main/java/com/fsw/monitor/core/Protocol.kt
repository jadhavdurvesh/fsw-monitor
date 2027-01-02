package com.fsw.monitor.core

import java.nio.ByteBuffer
import java.nio.ByteOrder

/** Mirrors firmware/FINAL_FSW_BLE/fsw_ble_protocol.h (little endian). */
object Fsw {
    const val SERVICE = "f5a10001-8e1b-4c3a-9b7e-5f5e0d1a0001"
    const val TELEMETRY = "f5a10002-8e1b-4c3a-9b7e-5f5e0d1a0001"
    const val CONTROL = "f5a10003-8e1b-4c3a-9b7e-5f5e0d1a0001"
    const val STATUS = "f5a10004-8e1b-4c3a-9b7e-5f5e0d1a0001"

    const val CMD_READY: Byte = 0x01
    const val CMD_STOP: Byte = 0x02
    const val CMD_STATUS: Byte = 0x03

    const val TELEMETRY_SIZE = 76
    const val STATUS_SIZE = 12
    const val MIN_MTU = 79

    const val BIT_ACCEL = 0x01
    const val BIT_LOAD = 0x02
    const val BIT_T1 = 0x04
    const val BIT_T2 = 0x08
    const val BIT_T3 = 0x10
    const val BIT_T4 = 0x20
    const val BIT_T5 = 0x40
    const val BIT_T6 = 0x80

    fun parseTelemetry(b: ByteArray): RawTelemetry? {
        if (b.size < TELEMETRY_SIZE) return null
        val bb = ByteBuffer.wrap(b).order(ByteOrder.LITTLE_ENDIAN)
        val version = bb.get(0).toInt() and 0xFF
        if (version != 1) return null
        return RawTelemetry(
            version = version,
            running = bb.get(1).toInt() and 0xFF,
            seq = bb.getShort(2).toInt() and 0xFFFF,
            elapsedMs = bb.getInt(4).toLong() and 0xFFFFFFFFL,
            t1 = bb.getFloat(8), dt1 = bb.getFloat(12), t2 = bb.getFloat(16), dt2 = bb.getFloat(20),
            force = bb.getFloat(24), x = bb.getFloat(28), y = bb.getFloat(32), z = bb.getFloat(36),
            vib = bb.getFloat(40),
            t3 = bb.getFloat(44), dt3 = bb.getFloat(48),
            t4 = bb.getFloat(52), dt4 = bb.getFloat(56),
            t5 = bb.getFloat(60), dt5 = bb.getFloat(64),
            t6 = bb.getFloat(68), dt6 = bb.getFloat(72),
        )
    }

    fun parseStatus(b: ByteArray): DeviceStatus? {
        if (b.size < STATUS_SIZE) return null
        val bb = ByteBuffer.wrap(b).order(ByteOrder.LITTLE_ENDIAN)
        val version = bb.get(0).toInt() and 0xFF
        if (version != 1) return null
        return DeviceStatus(
            version = version,
            running = bb.get(1).toInt() and 0xFF,
            sensorMask = bb.get(2).toInt() and 0xFF,
            wifi = bb.get(3).toInt() and 0xFF,
            uptimeS = bb.getInt(4).toLong() and 0xFFFFFFFFL,
            mtu = bb.getShort(8).toInt() and 0xFFFF,
            lastCmd = bb.get(10).toInt() and 0xFF,
            lastResult = bb.get(11).toInt() and 0xFF,
        )
    }
}
