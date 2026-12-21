// =====================================================================
//  FSW Monitor - BLE protocol (shared by firmware, Windows app, Android app)
//  Little-endian, packed. Mirrors the values the firmware already sends
//  to the Python server, so BLE and WiFi data are identical.
// =====================================================================
#pragma once
#include <stdint.h>

#define FSW_BLE_VERSION 1

#define FSW_SVC_UUID    "f5a10001-8e1b-4c3a-9b7e-5f5e0d1a0001"
#define FSW_TELEM_UUID  "f5a10002-8e1b-4c3a-9b7e-5f5e0d1a0001"  // NOTIFY  (one packet per sample)
#define FSW_CTRL_UUID   "f5a10003-8e1b-4c3a-9b7e-5f5e0d1a0001"  // WRITE   (1 byte opcode)
#define FSW_STATUS_UUID "f5a10004-8e1b-4c3a-9b7e-5f5e0d1a0001"  // READ | NOTIFY

// Control opcodes - map 1:1 to the existing website / serial commands
#define FSW_CMD_READY   0x01   // same as READY  (capture baselines + start)
#define FSW_CMD_STOP    0x02   // same as STOP
#define FSW_CMD_STATUS  0x03   // request a STATUS notification

// STATUS sensor bits
#define FSW_BIT_ACCEL 0x01
#define FSW_BIT_LOAD  0x02
#define FSW_BIT_T1    0x04
#define FSW_BIT_T2    0x08

#pragma pack(push, 1)

// Telemetry packet (44 bytes). Invalid / sensor-error values are NaN.
struct FswTelemetry {
  uint8_t  version;                 // FSW_BLE_VERSION
  uint8_t  running;                 // 1 while an experiment is running
  uint16_t seq;                     // wraps; gaps = lost packets
  uint32_t elapsed_ms;
  float temperature1_C;
  float temp1_change_C;             // |T1 - baseline|   (as in v1 firmware)
  float temperature2_C;
  float temp2_change_C;
  float force_N;                    // |force|           (as in v1 firmware)
  float x_ms2, y_ms2, z_ms2;        // |a - baseline|    (as in v1 firmware)
  float vibration_resultant_ms2;
};

// Status (12 bytes), notified every 1 s and on command
struct FswStatus {
  uint8_t  version;
  uint8_t  running;
  uint8_t  sensorMask;              // FSW_BIT_* = sensor initialised OK
  uint8_t  wifiConnected;
  uint32_t uptime_s;
  uint16_t mtu;
  uint8_t  lastCmd;
  uint8_t  lastResult;              // 0 = OK, 3 = sensors not ready
};

#pragma pack(pop)

static_assert(sizeof(FswTelemetry) == 44, "FswTelemetry must be 44 bytes");
static_assert(sizeof(FswStatus) == 12, "FswStatus must be 12 bytes");
