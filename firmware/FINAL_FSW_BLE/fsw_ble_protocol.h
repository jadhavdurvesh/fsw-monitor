// bluetooth packet formats
// these are the same values the code already sends to the server
// numbers are little endian (the esp32 does it like this by default)
#pragma once
#include <stdint.h>

#define FSW_BLE_VERSION 1

#define FSW_SVC_UUID    "f5a10001-8e1b-4c3a-9b7e-5f5e0d1a0001"
#define FSW_TELEM_UUID  "f5a10002-8e1b-4c3a-9b7e-5f5e0d1a0001"  // readings go to the app here
#define FSW_CTRL_UUID   "f5a10003-8e1b-4c3a-9b7e-5f5e0d1a0001"  // app writes commands here
#define FSW_STATUS_UUID "f5a10004-8e1b-4c3a-9b7e-5f5e0d1a0001"  // sensor status

// commands from the app (same as typing READY / STOP in the serial monitor)
#define FSW_CMD_READY   0x01
#define FSW_CMD_STOP    0x02
#define FSW_CMD_STATUS  0x03   // just asks for the status again

// bits used in sensorMask
#define FSW_BIT_ACCEL 0x01
#define FSW_BIT_LOAD  0x02
#define FSW_BIT_T1    0x04
#define FSW_BIT_T2    0x08
#define FSW_BIT_T3    0x10
#define FSW_BIT_T4    0x20
#define FSW_BIT_T5    0x40
#define FSW_BIT_T6    0x80

#pragma pack(push, 1)

// one reading, 44 bytes. a value is NaN if that sensor has an error
struct FswTelemetry {
  uint8_t  version;
  uint8_t  running;                 // 1 while the experiment is running
  uint16_t seq;                     // counts up, a jump means a lost packet
  uint32_t elapsed_ms;
  float temperature1_C;
  float temp1_change_C;
  float temperature2_C;
  float temp2_change_C;
  float force_N;
  float x_ms2, y_ms2, z_ms2;
  float vibration_resultant_ms2;
  // New channels are appended so older 44-byte clients still parse the original fields.
  float temperature3_C, temp3_change_C;
  float temperature4_C, temp4_change_C;
  float temperature5_C, temp5_change_C;
  float temperature6_C, temp6_change_C;
};

// status, 12 bytes, sent every 1 second
struct FswStatus {
  uint8_t  version;
  uint8_t  running;
  uint8_t  sensorMask;              // which sensors started ok (FSW_BIT_...)
  uint8_t  wifiConnected;
  uint32_t uptime_s;
  uint16_t mtu;
  uint8_t  lastCmd;
  uint8_t  lastResult;              // 0 = ok, 3 = sensors not ready
};

#pragma pack(pop)

static_assert(sizeof(FswTelemetry) == 76, "FswTelemetry must be 76 bytes");
static_assert(sizeof(FswStatus) == 12, "FswStatus must be 12 bytes");
