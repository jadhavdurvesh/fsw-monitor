#include <cstdio>
#include <cmath>
#include <cstring>
#include "../../firmware/FINAL_FSW_BLE/fsw_ble_protocol.h"
int main(){
  FswTelemetry t; memset(&t,0,sizeof t);
  t.version=1; t.running=1; t.seq=513; t.elapsed_ms=123456;
  t.temperature1_C=412.25f; t.temp1_change_C=18.5f; t.temperature2_C=NAN; t.temp2_change_C=NAN;
  t.temperature6_C=612.5f; t.temp6_change_C=6.25f;
  t.force_N=1234.5f; t.x_ms2=0.25f; t.y_ms2=0.5f; t.z_ms2=0.75f; t.vibration_resultant_ms2=1.0f;
  FILE*f=fopen("telem.bin","wb"); fwrite(&t,sizeof t,1,f); fclose(f);
  FswStatus s; memset(&s,0,sizeof s); s.version=1; s.running=1; s.sensorMask=0x0B; s.wifiConnected=1; s.uptime_s=3600; s.mtu=247; s.lastCmd=1; s.lastResult=3;
  f=fopen("status.bin","wb"); fwrite(&s,sizeof s,1,f); fclose(f);
}
