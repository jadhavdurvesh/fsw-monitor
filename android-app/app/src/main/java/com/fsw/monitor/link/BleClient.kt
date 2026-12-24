package com.fsw.monitor.link

import android.annotation.SuppressLint
import android.bluetooth.BluetoothAdapter
import android.bluetooth.BluetoothDevice
import android.bluetooth.BluetoothGatt
import android.bluetooth.BluetoothGattCallback
import android.bluetooth.BluetoothGattCharacteristic
import android.bluetooth.BluetoothGattDescriptor
import android.bluetooth.BluetoothManager
import android.bluetooth.BluetoothProfile
import android.bluetooth.BluetoothStatusCodes
import android.bluetooth.le.BluetoothLeScanner
import android.bluetooth.le.ScanCallback
import android.bluetooth.le.ScanResult
import android.bluetooth.le.ScanSettings
import android.content.Context
import android.os.Build
import android.os.Handler
import android.os.Looper
import com.fsw.monitor.core.ConnState
import com.fsw.monitor.core.DeviceStatus
import com.fsw.monitor.core.Fsw
import com.fsw.monitor.core.RawTelemetry
import java.util.UUID

data class FoundDevice(val address: String, val name: String, val rssi: Int)

/**
 * Bluetooth LE client for the FSW ESP32. Every callback to the outside is delivered on the main thread.
 * Flow: scan -> connect -> discover services -> ask for MTU 247 -> subscribe (status, telemetry) -> ready.
 */
@SuppressLint("MissingPermission")   // the UI asks for the permissions before calling these
class BleClient(private val ctx: Context) {
    var onDeviceFound: ((FoundDevice) -> Unit)? = null
    var onScanning: ((Boolean) -> Unit)? = null
    var onTelemetry: ((RawTelemetry) -> Unit)? = null
    var onStatus: ((DeviceStatus) -> Unit)? = null
    var onConnection: ((ConnState, String) -> Unit)? = null

    var state = ConnState.Disconnected; private set
    var mtu = 0; private set
    var deviceName = ""; private set

    private val main = Handler(Looper.getMainLooper())
    private val adapter: BluetoothAdapter? = (ctx.getSystemService(Context.BLUETOOTH_SERVICE) as? BluetoothManager)?.adapter
    val isEnabled: Boolean get() = adapter?.isEnabled == true

    private val svcUuid = UUID.fromString(Fsw.SERVICE)
    private val telemUuid = UUID.fromString(Fsw.TELEMETRY)
    private val ctrlUuid = UUID.fromString(Fsw.CONTROL)
    private val statusUuid = UUID.fromString(Fsw.STATUS)
    private val cccd = UUID.fromString("00002902-0000-1000-8000-00805f9b34fb")

    // ---------------------------------------------------------------- scanning
    private var scanner: BluetoothLeScanner? = null
    private var scanning = false
    private val fswAddresses = HashSet<String>()
    private val names = HashMap<String, String>()
    private val lastRaised = HashMap<String, Long>()

    private val scanCb = object : ScanCallback() {
        override fun onScanResult(callbackType: Int, r: ScanResult) {
            val rec = r.scanRecord
            val name = rec?.deviceName ?: r.device.name ?: ""
            val isFsw = rec?.serviceUuids?.any { it.uuid == svcUuid } == true || name.startsWith("FSW-Monitor")
            val addr = r.device.address
            if (isFsw) fswAddresses.add(addr)
            if (addr !in fswAddresses) return
            val nameChanged = name.isNotEmpty() && names[addr] != name
            if (name.isNotEmpty()) names[addr] = name
            val now = System.currentTimeMillis()
            if (nameChanged || addr !in lastRaised || now - (lastRaised[addr] ?: 0L) > 1500) {
                lastRaised[addr] = now
                onDeviceFound?.invoke(FoundDevice(addr, names[addr] ?: "", r.rssi))
            }
        }

        override fun onScanFailed(errorCode: Int) { scanning = false; onScanning?.invoke(false) }
    }

    fun startScan() {
        val sc = adapter?.bluetoothLeScanner ?: return
        if (scanning) return
        fswAddresses.clear(); names.clear(); lastRaised.clear()
        scanner = sc; scanning = true
        onScanning?.invoke(true)
        // no service filter: the name may be in the scan response, which carries no UUID
        sc.startScan(null, ScanSettings.Builder().setScanMode(ScanSettings.SCAN_MODE_LOW_LATENCY).build(), scanCb)
    }

    fun stopScan() {
        if (!scanning) return
        try { scanner?.stopScan(scanCb) } catch (_: Exception) {}
        scanning = false
        onScanning?.invoke(false)
    }

    // -------------------------------------------------------------- connecting
    private var gatt: BluetoothGatt? = null
    private var ctrl: BluetoothGattCharacteristic? = null
    private var telem: BluetoothGattCharacteristic? = null
    private var status: BluetoothGattCharacteristic? = null
    private var address = ""
    private var userDisconnect = false
    private var attempts = 0
    private var step = 0

    fun connect(address: String, name: String) {
        userDisconnect = false; attempts = 0
        this.address = address
        deviceName = name.ifEmpty { "FSW Monitor" }
        stopScan()
        open(false)
    }

    private fun open(isReconnect: Boolean) {
        closeGatt()
        setState(if (isReconnect) ConnState.Reconnecting else ConnState.Connecting, if (isReconnect) "" else "Connecting to $deviceName…")
        val dev = adapter?.getRemoteDevice(address)
        if (dev == null) { fail("Bluetooth is not available on this phone."); return }
        gatt = dev.connectGatt(ctx, false, gattCb, BluetoothDevice.TRANSPORT_LE)
    }

    fun disconnect() {
        userDisconnect = true
        main.removeCallbacksAndMessages(null)
        closeGatt()
        setState(ConnState.Disconnected, "Disconnected")
    }

    private fun closeGatt() {
        try { gatt?.disconnect() } catch (_: Exception) {}
        try { gatt?.close() } catch (_: Exception) {}
        gatt = null; ctrl = null; telem = null; status = null; mtu = 0
    }

    private fun fail(msg: String) {
        closeGatt()
        setState(ConnState.Disconnected, msg)
    }

    private fun setState(s: ConnState, msg: String) {
        state = s
        onConnection?.invoke(s, msg)
    }

    private val gattCb = object : BluetoothGattCallback() {
        override fun onConnectionStateChange(g: BluetoothGatt, st: Int, newState: Int) {
            main.post {
                if (g !== gatt) { try { g.close() } catch (_: Exception) {}; return@post }   // old connection
                if (newState == BluetoothProfile.STATE_CONNECTED) g.discoverServices()
                else if (newState == BluetoothProfile.STATE_DISCONNECTED) linkLost()
            }
        }

        override fun onServicesDiscovered(g: BluetoothGatt, st: Int) {
            main.post {
                if (g !== gatt) return@post
                val svc = g.getService(svcUuid)
                if (st != BluetoothGatt.GATT_SUCCESS || svc == null) { fail("FSW service not found on this device."); return@post }
                ctrl = svc.getCharacteristic(ctrlUuid)
                telem = svc.getCharacteristic(telemUuid)
                status = svc.getCharacteristic(statusUuid)
                if (ctrl == null || telem == null || status == null) { fail("Firmware is missing characteristics."); return@post }
                if (!g.requestMtu(247)) { step = 0; subscribe() }       // the answer arrives in onMtuChanged
            }
        }

        override fun onMtuChanged(g: BluetoothGatt, newMtu: Int, st: Int) {
            main.post {
                if (g !== gatt) return@post
                if (st == BluetoothGatt.GATT_SUCCESS) mtu = newMtu
                step = 0; subscribe()
            }
        }

        override fun onDescriptorWrite(g: BluetoothGatt, d: BluetoothGattDescriptor, st: Int) {
            main.post {
                if (g !== gatt) return@post
                if (st != BluetoothGatt.GATT_SUCCESS) { fail("Could not subscribe to data."); return@post }
                step++; subscribe()
            }
        }

        // Android 12 and older
        @Deprecated("Deprecated in Java")
        @Suppress("DEPRECATION")
        override fun onCharacteristicChanged(g: BluetoothGatt, c: BluetoothGattCharacteristic) {
            c.value?.let { handle(c.uuid, it.copyOf()) }
        }

        // Android 13 and newer
        override fun onCharacteristicChanged(g: BluetoothGatt, c: BluetoothGattCharacteristic, value: ByteArray) {
            handle(c.uuid, value.copyOf())
        }
    }

    private fun handle(uuid: UUID, bytes: ByteArray) {
        when (uuid) {
            telemUuid -> Fsw.parseTelemetry(bytes)?.let { t -> main.post { onTelemetry?.invoke(t) } }
            statusUuid -> Fsw.parseStatus(bytes)?.let { s -> main.post { onStatus?.invoke(s) } }
        }
    }

    /** Turns on notifications one characteristic at a time (Android allows one GATT operation at once). */
    @Suppress("DEPRECATION")
    private fun subscribe() {
        val g = gatt ?: return
        val ch = when (step) { 0 -> status; 1 -> telem; else -> null }
        if (ch == null) { ready(); return }
        g.setCharacteristicNotification(ch, true)
        val d = ch.getDescriptor(cccd)
        if (d == null) { fail("Could not subscribe to data."); return }
        val ok = if (Build.VERSION.SDK_INT >= 33)
            g.writeDescriptor(d, BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE) == BluetoothStatusCodes.SUCCESS
        else { d.value = BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE; g.writeDescriptor(d) }
        if (!ok) fail("Could not subscribe to data.")
    }

    private fun ready() {
        attempts = 0
        setState(ConnState.Connected, "Connected to $deviceName")
        send(Fsw.CMD_STATUS)
    }

    private fun linkLost() {
        val wasUp = state == ConnState.Connected || state == ConnState.Reconnecting
        closeGatt()
        if (userDisconnect) { setState(ConnState.Disconnected, "Disconnected"); return }
        if (!wasUp) { setState(ConnState.Disconnected, "Could not connect to $deviceName."); return }
        if (attempts >= 15) { setState(ConnState.Disconnected, "Could not reconnect. Tap Connect to try again."); return }
        if (state == ConnState.Connected) setState(ConnState.Reconnecting, "Connection lost, reconnecting…")
        else setState(ConnState.Reconnecting, "")
        attempts++
        main.postDelayed({ if (!userDisconnect && state == ConnState.Reconnecting) open(true) }, 2000)
    }

    // ---------------------------------------------------------------- commands
    @Suppress("DEPRECATION")
    fun send(cmd: Byte): Boolean {
        val g = gatt ?: return false
        val c = ctrl ?: return false
        return try {
            if (Build.VERSION.SDK_INT >= 33)
                g.writeCharacteristic(c, byteArrayOf(cmd), BluetoothGattCharacteristic.WRITE_TYPE_DEFAULT) == BluetoothStatusCodes.SUCCESS
            else { c.writeType = BluetoothGattCharacteristic.WRITE_TYPE_DEFAULT; c.value = byteArrayOf(cmd); g.writeCharacteristic(c) }
        } catch (_: Exception) { false }
    }
}
