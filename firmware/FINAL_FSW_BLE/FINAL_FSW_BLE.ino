
#include <WiFi.h>
#include <WiFiClient.h>
#include <HTTPClient.h>
#include <Wire.h>
#include <Adafruit_Sensor.h>
#include <Adafruit_ADXL345_U.h>
#include "HX711.h"
#include <math.h>
#include <NimBLEDevice.h>        // bluetooth library (NimBLE-Arduino)
#include <esp_mac.h>              // ESP32 MAC address API
#include "fsw_ble_protocol.h"    // packet formats for bluetooth

// ==================================================
// 1. WIFI SETTINGS
// ==================================================

const char* WIFI_SSID = "POCO M2 Pro";
const char* WIFI_PASSWORD = "12345678";

// ==================================================
// 2. PYTHON FLASK SERVER SETTINGS
// ==================================================

const char* SERVER_IP = "10.100.239.62";
const int SERVER_PORT = 5000;

String SERVER_URL = "";
bool serverConfigured = false;

// ==================================================
// 3. SENSOR PIN CONFIGURATION
// ==================================================

// ADXL345
#define ACCEL_SDA 21
#define ACCEL_SCL 22

// HX711
#define HX_DOUT 26
#define HX_SCK 27

// MAX6675 SENSOR 1
#define TEMP1_DO 19
#define TEMP1_CS 5

// MAX6675 SENSOR 2
#define TEMP2_DO 23
#define TEMP2_CS 17
#define TEMP3_DO 32
#define TEMP3_CS 16
#define TEMP4_DO 33
#define TEMP4_CS 25
#define TEMP5_DO 34
#define TEMP5_CS 13
#define TEMP6_DO 35
#define TEMP6_CS 14

// Shared MAX6675 clock
#define TEMP_CLK 18

// ==================================================
// 4. SENSOR OBJECTS
// ==================================================

Adafruit_ADXL345_Unified accel =
    Adafruit_ADXL345_Unified(12345);

HX711 scale;

// ==================================================
// 5. EXPERIMENT SETTINGS
// ==================================================

const float calibrationFactor = 856.54f;
const float GRAVITY = 9.80665f;

const int BASELINE_SAMPLES = 100;
const int TEMP_BASELINE_SAMPLES = 10;

const unsigned long SAMPLE_INTERVAL = 500;
const unsigned long COMMAND_INTERVAL = 500;

// ==================================================
// 6. WIFI STATE VARIABLES
// ==================================================

bool wifiAttemptActive = false;
bool wifiConnectedAnnounced = false;

unsigned long wifiAttemptStarted = 0;
unsigned long lastCommandTime = 0;
unsigned long lastSampleTime = 0;

const unsigned long WIFI_CONNECT_TIMEOUT = 20000;

// ==================================================
// 7. SENSOR STATUS
// ==================================================

bool accelReady = false;
bool loadReady = false;
bool temp1Ready = false;
bool temp2Ready = false;
bool temp3Ready = false, temp4Ready = false, temp5Ready = false, temp6Ready = false;

bool baselineCaptured = false;
bool measurementRunning = false;

// ==================================================
// 8. BASELINE VARIABLES
// ==================================================

float baselineX = 0;
float baselineY = 0;
float baselineZ = 0;

float baselineTemperature1 = 0;
float baselineTemperature2 = 0;
float baselineTemperature3 = NAN, baselineTemperature4 = NAN, baselineTemperature5 = NAN, baselineTemperature6 = NAN;

// ==================================================
// 9. MAXIMUM VALUES
// ==================================================

float maxForce = 0;
float maxVibration = 0;

float maxTemperatureChange1 = 0;
float maxTemperatureChange2 = 0;
float maxTemperatureChange3 = 0, maxTemperatureChange4 = 0, maxTemperatureChange5 = 0, maxTemperatureChange6 = 0;

// ==================================================
// 10. EXPERIMENT TIMING
// ==================================================

unsigned long experimentStartTime = 0;

// ==================================================
// BLUETOOTH VARIABLES
// ==================================================

// what wifi does when the app is connected by bluetooth
//   0 = always send wifi like the old code
//   1 = auto: send wifi if the server answers, if it doesnt answer then
//       stop trying for 30 sec (waiting for the server makes the readings slow)
//   2 = dont send wifi when the app is connected
// if no app is connected wifi works the same as before
#define WIFI_MODE_WITH_BLE 1
const unsigned long WIFI_BACKOFF_MS = 30000;
unsigned long wifiBackoffUntil = 0;

volatile bool    bleClientConnected = false;
volatile uint16_t bleMtu = 23;
volatile uint8_t bleCommand = 0;          // set when the app sends a command, loop() runs it
uint16_t bleSeq = 0;
uint8_t  bleLastCmd = 0;
uint8_t  bleLastResult = 0;
unsigned long bleLastStatusTime = 0;

NimBLECharacteristic* bleTelemChar  = nullptr;
NimBLECharacteristic* bleStatusChar = nullptr;

inline bool bleSkipWiFi() {
    if (!bleClientConnected) return false;
    if (WIFI_MODE_WITH_BLE == 0) return false;
    if (WIFI_MODE_WITH_BLE == 2) return true;
    return (long)(wifiBackoffUntil - millis()) > 0;     // auto mode: skip only while waiting
}

// ==================================================
// 11. MAX6675 DIRECT READING
// ==================================================

float readMAX6675(int dataPin, int selectPin) {

    // Deselect all MAX6675 modules
    digitalWrite(TEMP1_CS, HIGH);
    digitalWrite(TEMP2_CS, HIGH);
    digitalWrite(TEMP3_CS, HIGH);
    digitalWrite(TEMP4_CS, HIGH);
    digitalWrite(TEMP5_CS, HIGH);
    digitalWrite(TEMP6_CS, HIGH);

    // Select required sensor
    digitalWrite(selectPin, LOW);

    delayMicroseconds(10);

    uint16_t rawData = 0;

    for (int i = 0; i < 16; i++) {

        digitalWrite(TEMP_CLK, HIGH);
        delayMicroseconds(2);

        rawData <<= 1;

        if (digitalRead(dataPin)) {
            rawData |= 1;
        }

        digitalWrite(TEMP_CLK, LOW);
        delayMicroseconds(2);
    }

    digitalWrite(selectPin, HIGH);

    // D2 indicates an open thermocouple. Zero also indicates an absent
    // module when its SO line is held low by a pulldown resistor.
    if ((rawData & 0x0004) || rawData == 0) {
        return NAN;
    }

    uint16_t temperatureBits =
        (rawData >> 3) & 0x0FFF;

    return temperatureBits * 0.25f;
}

// ==================================================
// 12. WIFI STATUS
// ==================================================

void printWiFiConnected() {

    Serial.println("\n================================");
    Serial.println("WIFI CONNECTED SUCCESSFULLY");

    Serial.print("ESP32 IP: ");
    Serial.println(WiFi.localIP());

    Serial.print("WIFI SSID: ");
    Serial.println(WiFi.SSID());

    Serial.print("SIGNAL: ");
    Serial.print(WiFi.RSSI());
    Serial.println(" dBm");

    Serial.println("================================");
}

// ==================================================
// 13. BEGIN WIFI CONNECTION
// ==================================================

void beginWiFiAttempt() {

    Serial.println("\nStarting WiFi connection...");

    WiFi.mode(WIFI_STA);
    WiFi.setSleep(false);
    WiFi.setAutoReconnect(false);

    WiFi.begin(WIFI_SSID, WIFI_PASSWORD);

    wifiAttemptStarted = millis();
    wifiAttemptActive = true;
}

// ==================================================
// 14. INITIAL WIFI CONNECTION
// ==================================================

void connectWiFi() {

    beginWiFiAttempt();

    Serial.println("Connecting to hotspot...");

    unsigned long startTime = millis();

    while (
        WiFi.status() != WL_CONNECTED &&
        millis() - startTime < 10000
    ) {

        delay(500);
        Serial.print(".");
    }

    if (WiFi.status() == WL_CONNECTED) {

        wifiAttemptActive = false;
        wifiConnectedAnnounced = true;
        serverConfigured = true;

        printWiFiConnected();
    }
    else {

        Serial.println("\nWiFi connection pending.");
        Serial.println("Automatic reconnection enabled.");
    }
}

// ==================================================
// 15. MAINTAIN WIFI CONNECTION
// ==================================================

void maintainNetwork() {

    if (WiFi.status() != WL_CONNECTED) {

        serverConfigured = false;
        wifiConnectedAnnounced = false;

        if (!wifiAttemptActive) {

            beginWiFiAttempt();
            return;
        }

        if (
            millis() - wifiAttemptStarted >=
            WIFI_CONNECT_TIMEOUT
        ) {

            Serial.println("\nWiFi connection timeout.");
            Serial.println("Retrying WiFi connection...");

            wifiAttemptActive = false;

            WiFi.disconnect(false, false);

            delay(300);

            beginWiFiAttempt();
        }

        return;
    }

    wifiAttemptActive = false;
    serverConfigured = true;

    if (!wifiConnectedAnnounced) {

        wifiConnectedAnnounced = true;

        printWiFiConnected();

        Serial.println("\nPython server address:");
        Serial.println(SERVER_URL);

        Serial.println("Waiting for Flask server...");
    }
}

// ==================================================
// 16. HTTP POST COMMUNICATION
// ==================================================

int sendHTTPPost(
    const String& endpoint,
    const String& payload
) {

    if (bleSkipWiFi()) {                 // wifi is paused
        return -3;
    }

    if (
        WiFi.status() != WL_CONNECTED ||
        !serverConfigured
    ) {

        Serial.println("HTTP ERROR: WIFI NOT AVAILABLE");
        return -1;
    }

    WiFiClient client;
    HTTPClient http;

    String url = SERVER_URL + endpoint;

    http.setConnectTimeout(2000);
    http.setTimeout(2500);

    if (!http.begin(client, url)) {

        Serial.println("HTTP INITIALIZATION FAILED");
        return -2;
    }

    http.addHeader(
        "Content-Type",
        "application/json"
    );

    int httpCode = http.POST(payload);

    http.end();

    Serial.print("HTTP POST ");
    Serial.print(endpoint);
    Serial.print(" : ");

    if (httpCode >= 200 && httpCode < 300) {

        Serial.print("SUCCESS - ");
        Serial.println(httpCode);
    }
    else {

        Serial.print("FAILED - ");
        Serial.println(httpCode);
    }

    return httpCode;
}

// ==================================================
// 17. SEND EXPERIMENT EVENTS
// ==================================================

bool sendExperimentEvent(const char* eventName) {

    String payload = "{\"event\":\"";
    payload += eventName;
    payload += "\"}";

    int result = sendHTTPPost(
        "/api/event",
        payload
    );

    return result >= 200 && result < 300;
}

// ==================================================
// 18. JSON NUMBER HELPER
// ==================================================

void addJsonNumber(
    String& json,
    const char* key,
    float value,
    int decimals
) {

    json += "\"";
    json += key;
    json += "\":";

    if (isnan(value) || isinf(value)) {
        json += "null";
    }
    else {
        json += String(value, decimals);
    }

    json += ",";
}

// ==================================================
// 19. TRANSMIT SENSOR DATA TO PYTHON
// ==================================================

bool sendSensorData(
    unsigned long elapsedTime,
    float temperature1,
    float change1,
    float temperature2,
    float change2,
    float temperature3, float change3,
    float temperature4, float change4,
    float temperature5, float change5,
    float temperature6, float change6,
    float forceN,
    float x,
    float y,
    float z,
    float vibration
) {

    String payload;
    payload.reserve(450);

    payload = "{";

    payload += "\"elapsed_ms\":";
    payload += String(elapsedTime);
    payload += ",";

    addJsonNumber(
        payload, "temperature1_C",
        temperature1, 2
    );

    addJsonNumber(
        payload, "temp1_change_C",
        change1, 2
    );

    addJsonNumber(
        payload, "temperature2_C",
        temperature2, 2
    );

    addJsonNumber(
        payload, "temp2_change_C",
        change2, 2
    );

    addJsonNumber(payload, "temperature3_C", temperature3, 2);
    addJsonNumber(payload, "temp3_change_C", change3, 2);
    addJsonNumber(payload, "temperature4_C", temperature4, 2);
    addJsonNumber(payload, "temp4_change_C", change4, 2);
    addJsonNumber(payload, "temperature5_C", temperature5, 2);
    addJsonNumber(payload, "temp5_change_C", change5, 2);
    addJsonNumber(payload, "temperature6_C", temperature6, 2);
    addJsonNumber(payload, "temp6_change_C", change6, 2);

    addJsonNumber(
        payload, "force_N",
        forceN, 3
    );

    addJsonNumber(
        payload, "x_ms2",
        x, 3
    );

    addJsonNumber(
        payload, "y_ms2",
        y, 3
    );

    addJsonNumber(
        payload, "z_ms2",
        z, 3
    );

    addJsonNumber(
        payload, "vibration_resultant_ms2",
        vibration, 3
    );

    // Remove final comma
    if (payload.endsWith(",")) {
        payload.remove(payload.length() - 1);
    }

    payload += "}";

    int result = sendHTTPPost(
        "/api/data",
        payload
    );

    return result >= 200 && result < 300;
}

// ==================================================
// 20. GET WEBSITE COMMAND
// ==================================================

String getServerCommand() {

    if (bleSkipWiFi()) {                 // wifi is paused
        return "";
    }

    if (
        WiFi.status() != WL_CONNECTED ||
        !serverConfigured
    ) {
        return "";
    }

    WiFiClient client;
    HTTPClient http;

    String url = SERVER_URL + "/api/command";

    http.setConnectTimeout(1500);
    http.setTimeout(2000);

    if (!http.begin(client, url)) {
        return "";
    }

    int httpCode = http.GET();

    String command = "";

    if (httpCode == 200) {

        command = http.getString();

        command.trim();
        command.toUpperCase();
    }
    else {

        Serial.print("SERVER COMMAND ERROR: ");
        Serial.println(httpCode);
    }

    http.end();

    return command;
}

// ==================================================
// 21. INITIALIZE ALL FOUR SENSOR CHANNELS
// ==================================================

void initializeSensors() {

    // ADXL345
    Serial.println("\nTESTING ADXL345");

    Wire.begin(ACCEL_SDA, ACCEL_SCL);

    if (accel.begin(0x53)) {

        accelReady = true;

        accel.setRange(ADXL345_RANGE_16_G);
        accel.setDataRate(ADXL345_DATARATE_100_HZ);

        Serial.println("ADXL345: COMMUNICATION SUCCESS");
    }
    else {

        Serial.println("ADXL345: COMMUNICATION FAILED");
    }

    // HX711
    Serial.println("\nTESTING HX711");

    scale.begin(HX_DOUT, HX_SCK);

    if (scale.wait_ready_timeout(3000)) {

        loadReady = true;

        scale.set_scale(calibrationFactor);

        Serial.println("HX711: COMMUNICATION SUCCESS");

        Serial.print("RAW ADC: ");
        Serial.println(scale.read());
    }
    else {

        Serial.println("HX711: COMMUNICATION FAILED");
    }

    // MAX6675 PIN INITIALIZATION
    Serial.println("\nINITIALIZING FIVE MAX6675 MODULES");

    pinMode(TEMP_CLK, OUTPUT);

    pinMode(TEMP1_CS, OUTPUT);
    pinMode(TEMP2_CS, OUTPUT);
    pinMode(TEMP3_CS, OUTPUT);
    pinMode(TEMP4_CS, OUTPUT);
    pinMode(TEMP5_CS, OUTPUT);
    pinMode(TEMP6_CS, OUTPUT);

    pinMode(TEMP1_DO, INPUT_PULLDOWN);
    pinMode(TEMP2_DO, INPUT_PULLDOWN);
    pinMode(TEMP3_DO, INPUT_PULLDOWN);
    pinMode(TEMP4_DO, INPUT_PULLDOWN);
    pinMode(TEMP5_DO, INPUT); // GPIO34 is input-only and has no internal pull resistor.
    pinMode(TEMP6_DO, INPUT); // GPIO35 is input-only and has no internal pull resistor.

    digitalWrite(TEMP_CLK, LOW);

    digitalWrite(TEMP1_CS, HIGH);
    digitalWrite(TEMP2_CS, HIGH);
    digitalWrite(TEMP3_CS, HIGH);
    digitalWrite(TEMP4_CS, HIGH);
    digitalWrite(TEMP5_CS, HIGH);
    digitalWrite(TEMP6_CS, HIGH);

    delay(300);

    // MAX6675 SENSOR 1
    Serial.println("\nTESTING MAX6675 SENSOR 1");

    float initialTemp1 = readMAX6675(
        TEMP1_DO,
        TEMP1_CS
    );

    if (!isnan(initialTemp1)) {

        temp1Ready = true;

        Serial.println("MAX6675 SENSOR 1: SUCCESS");

        Serial.print("INITIAL TEMP 1: ");
        Serial.print(initialTemp1, 2);
        Serial.println(" C");
    }
    else {

        Serial.println("MAX6675 SENSOR 1: FAILED");
    }

    // MAX6675 SENSOR 2
    Serial.println("\nTESTING MAX6675 SENSOR 2");

    float initialTemp2 = readMAX6675(
        TEMP2_DO,
        TEMP2_CS
    );

    if (!isnan(initialTemp2)) {

        temp2Ready = true;

        Serial.println("MAX6675 SENSOR 2: SUCCESS");

        Serial.print("INITIAL TEMP 2: ");
        Serial.print(initialTemp2, 2);
        Serial.println(" C");
    }
    else {

        Serial.println("MAX6675 SENSOR 2: FAILED");
    }

    temp3Ready = !isnan(readMAX6675(TEMP3_DO, TEMP3_CS));
    temp4Ready = !isnan(readMAX6675(TEMP4_DO, TEMP4_CS));
    temp5Ready = !isnan(readMAX6675(TEMP5_DO, TEMP5_CS));
    temp6Ready = !isnan(readMAX6675(TEMP6_DO, TEMP6_CS));

    // FINAL REPORT
    Serial.println("\n================================");
    Serial.println("FIVE THERMOCOUPLE COMMUNICATION REPORT");
    Serial.println("================================");

    Serial.println(
        accelReady ? "ADXL345: PASS" : "ADXL345: FAIL"
    );

    Serial.println(
        loadReady ? "HX711: PASS" : "HX711: FAIL"
    );

    Serial.println(
        temp1Ready ? "MAX6675 SENSOR 1: PASS"
                   : "MAX6675 SENSOR 1: FAIL"
    );

    Serial.println(
        temp2Ready ? "MAX6675 SENSOR 2: PASS"
                   : "MAX6675 SENSOR 2: FAIL"
    );

    Serial.println(temp6Ready ? "MAX6675 SENSOR 6: PASS" : "MAX6675 SENSOR 6: FAIL");
    Serial.println("================================");
}

// ==================================================
// 22. CAPTURE ALL SENSOR BASELINES
// ==================================================

void captureBaseline() {

    measurementRunning = false;
    baselineCaptured = false;

    Serial.println("\n================================");
    Serial.println("CAPTURING FOUR SENSOR BASELINES");
    Serial.println("================================");

    if (!accelReady || !loadReady) {

        Serial.println(
            "ERROR: ACCELEROMETER AND LOAD CELL MUST BE READY. THERMOCOUPLES ARE OPTIONAL."
        );

        return;
    }

    Serial.println("Keep accelerometer stationary.");
    Serial.println("Remove force from load cell.");

    // HX711 TARE
    Serial.println("\nHX711 TARE STARTED");

    if (!scale.wait_ready_timeout(3000)) {

        Serial.println("HX711 NOT READY");
        return;
    }

    scale.tare(20);

    Serial.println("HX711 BASELINE CAPTURED");

    // ADXL345 BASELINE
    Serial.println("\nADXL345 BASELINE STARTED");

    float sumX = 0;
    float sumY = 0;
    float sumZ = 0;

    for (int i = 0; i < BASELINE_SAMPLES; i++) {

        sensors_event_t event;

        accel.getEvent(&event);

        sumX += event.acceleration.x;
        sumY += event.acceleration.y;
        sumZ += event.acceleration.z;

        delay(10);
    }

    baselineX = sumX / BASELINE_SAMPLES;
    baselineY = sumY / BASELINE_SAMPLES;
    baselineZ = sumZ / BASELINE_SAMPLES;

    Serial.println("ADXL345 BASELINE CAPTURED");

    // TEMPERATURE BASELINES
    Serial.println("\nCAPTURING TEMPERATURE BASELINES");

    float temp1Sum = 0, temp2Sum = 0, temp3Sum = 0, temp4Sum = 0, temp5Sum = 0, temp6Sum = 0;

    int valid1 = 0, valid2 = 0, valid3 = 0, valid4 = 0, valid5 = 0, valid6 = 0;

    for (int i = 0; i < TEMP_BASELINE_SAMPLES; i++) {

        float t1 = readMAX6675(
            TEMP1_DO,
            TEMP1_CS
        );

        float t2 = readMAX6675(TEMP2_DO, TEMP2_CS);
        float t3 = readMAX6675(TEMP3_DO, TEMP3_CS);
        float t4 = readMAX6675(TEMP4_DO, TEMP4_CS);
        float t5 = readMAX6675(TEMP5_DO, TEMP5_CS);
        float t6 = readMAX6675(TEMP6_DO, TEMP6_CS);

        if (!isnan(t1)) {
            temp1Sum += t1;
            valid1++;
        }

        if (!isnan(t2)) { temp2Sum += t2; valid2++; }
        if (!isnan(t3)) { temp3Sum += t3; valid3++; }
        if (!isnan(t4)) { temp4Sum += t4; valid4++; }
        if (!isnan(t5)) { temp5Sum += t5; valid5++; }
        if (!isnan(t6)) { temp6Sum += t6; valid6++; }

        delay(250);
    }

    if (valid1 + valid2 + valid3 + valid4 + valid5 == 0) {
        Serial.println("No thermocouples connected; continuing without temperature channels.");
    }

    baselineTemperature1 = valid1 ? temp1Sum / valid1 : NAN;
    baselineTemperature2 = valid2 ? temp2Sum / valid2 : NAN;
    baselineTemperature3 = valid3 ? temp3Sum / valid3 : NAN;
    baselineTemperature4 = valid4 ? temp4Sum / valid4 : NAN;
    baselineTemperature5 = valid5 ? temp5Sum / valid5 : NAN;
    baselineTemperature6 = valid6 ? temp6Sum / valid6 : NAN;

    // DISPLAY BASELINES
    Serial.println("\n========== BASELINE ==========");

    Serial.printf("X: %.3f m/s2\n", baselineX);
    Serial.printf("Y: %.3f m/s2\n", baselineY);
    Serial.printf("Z: %.3f m/s2\n", baselineZ);

    Serial.println("FORCE: 0.000 N");

    Serial.printf(
        "TEMPERATURE 1: %.2f C\n",
        baselineTemperature1
    );

    Serial.printf(
        "TEMPERATURE 2: %.2f C\n",
        baselineTemperature2
    );

    Serial.printf("TEMPERATURE 6: %.2f C\\n", baselineTemperature6);
    Serial.println("==============================");

    // RESET MAXIMUM VALUES
    maxForce = 0;
    maxVibration = 0;

    maxTemperatureChange1 = 0;
    maxTemperatureChange2 = 0;
    maxTemperatureChange6 = 0;

    // START EXPERIMENT
    experimentStartTime = millis();
    lastSampleTime = experimentStartTime;

    baselineCaptured = true;
    measurementRunning = true;

    Serial.println("\nEXPERIMENT STARTED");
    Serial.println("All relative magnitudes are positive.");

    bool success = sendExperimentEvent("started");

    Serial.println(
        success
        ? "SERVER START EVENT: SUCCESS"
        : "SERVER START EVENT: FAILED"
    );
}

// ==================================================
// 23. STOP EXPERIMENT
// ==================================================

void stopExperiment() {

    bool wasRunning = measurementRunning;

    measurementRunning = false;

    if (!wasRunning) {
        Serial.println("EXPERIMENT WAS ALREADY STOPPED");
    }

    Serial.println("\n================================");
    Serial.println("EXPERIMENT STOPPED");
    Serial.println("================================");

    Serial.printf(
        "MAXIMUM FORCE: %.3f N\n",
        maxForce
    );

    Serial.printf(
        "MAXIMUM VIBRATION: %.3f m/s2\n",
        maxVibration
    );

    Serial.printf(
        "MAXIMUM TEMP 1 CHANGE: %.2f C\n",
        maxTemperatureChange1
    );

    Serial.printf(
        "MAXIMUM TEMP 2 CHANGE: %.2f C\n",
        maxTemperatureChange2
    );

    bool success = sendExperimentEvent("stopped");

    Serial.println(
        success
        ? "SERVER STOP EVENT: SUCCESS"
        : "SERVER STOP EVENT: FAILED"
    );
}

// ==================================================
// 24. SYSTEM STATUS
// ==================================================

void showStatus() {

    Serial.println("\n================================");
    Serial.println("SYSTEM COMMUNICATION STATUS");
    Serial.println("================================");

    Serial.println(
        accelReady ? "ADXL345: PASS" : "ADXL345: FAIL"
    );

    Serial.println(
        loadReady ? "HX711: PASS" : "HX711: FAIL"
    );

    Serial.println(
        temp1Ready ? "MAX6675 SENSOR 1: PASS"
                   : "MAX6675 SENSOR 1: FAIL"
    );

    Serial.println(
        temp2Ready ? "MAX6675 SENSOR 2: PASS"
                   : "MAX6675 SENSOR 2: FAIL"
    );

    Serial.println(
        WiFi.status() == WL_CONNECTED
        ? "WIFI: CONNECTED"
        : "WIFI: DISCONNECTED"
    );

    Serial.println(
        serverConfigured
        ? "PYTHON SERVER ADDRESS: CONFIGURED"
        : "PYTHON SERVER ADDRESS: WAITING FOR WIFI"
    );

    Serial.print("PYTHON SERVER IP: ");
    Serial.println(SERVER_IP);

    Serial.print("PYTHON SERVER URL: ");
    Serial.println(SERVER_URL);

    Serial.println(
        measurementRunning
        ? "EXPERIMENT: RUNNING"
        : "EXPERIMENT: STOPPED"
    );

    Serial.println(temp6Ready ? "MAX6675 SENSOR 6: PASS" : "MAX6675 SENSOR 6: FAIL");
    Serial.println("================================");
}

// ==================================================
// 25. SERIAL MONITOR COMMANDS
// ==================================================

void checkSerialCommand() {

    if (!Serial.available()) {
        return;
    }

    String command = Serial.readStringUntil('\n');

    command.trim();
    command.toUpperCase();

    if (command == "READY") {
        captureBaseline();
    }
    else if (command == "STOP") {
        stopExperiment();
    }
    else if (command == "STATUS") {
        showStatus();
    }
    else {
        Serial.println("COMMANDS: READY, STOP, STATUS");
    }
}

// ==================================================
// 26. WEBSITE COMMANDS
// ==================================================

void checkServerCommand() {

    if (!serverConfigured) {
        return;
    }

    if (
        millis() - lastCommandTime <
        COMMAND_INTERVAL
    ) {
        return;
    }

    lastCommandTime = millis();

    String command = getServerCommand();

    if (command == "READY") {

        Serial.println("\nWEBSITE COMMAND RECEIVED: READY");

        if (!measurementRunning) {
            captureBaseline();
        }
    }
    else if (command == "STOP") {

        Serial.println("\nWEBSITE COMMAND RECEIVED: STOP");

        stopExperiment();
    }
}

// ==================================================
// BLUETOOTH - SEND READINGS TO THE APP AND GET COMMANDS
// ==================================================

class FswServerCallbacks : public NimBLEServerCallbacks {

    void onConnect(
        NimBLEServer* server,
        NimBLEConnInfo& info
    ) override {

        bleClientConnected = true;

        // faster connection (15-30 ms)
        server->updateConnParams(
            info.getConnHandle(), 12, 24, 0, 400
        );

        Serial.println("\nBLE CLIENT CONNECTED");
    }

    void onDisconnect(
        NimBLEServer* server,
        NimBLEConnInfo& info,
        int reason
    ) override {

        bleClientConnected = false;
        bleMtu = 23;

        Serial.println("\nBLE CLIENT DISCONNECTED");

        NimBLEDevice::startAdvertising();
    }

    void onMTUChange(
        uint16_t mtu,
        NimBLEConnInfo& info
    ) override {

        bleMtu = mtu;
    }
};

class FswControlCallbacks : public NimBLECharacteristicCallbacks {

    void onWrite(
        NimBLECharacteristic* characteristic,
        NimBLEConnInfo& info
    ) override {

        NimBLEAttValue value = characteristic->getValue();

        if (value.size() >= 1) {
            // dont run it here, captureBaseline() takes a few seconds so loop() does it
            bleCommand = value.data()[0];
        }
    }
};

void bleNotifyStatus() {

    FswStatus s;

    s.version = FSW_BLE_VERSION;
    s.running = measurementRunning ? 1 : 0;

    s.sensorMask =
        (accelReady ? FSW_BIT_ACCEL : 0) |
        (loadReady  ? FSW_BIT_LOAD  : 0) |
        (temp1Ready ? FSW_BIT_T1    : 0) |
        (temp2Ready ? FSW_BIT_T2    : 0) |
        (temp3Ready ? FSW_BIT_T3    : 0) |
        (temp4Ready ? FSW_BIT_T4    : 0) |
        (temp5Ready ? FSW_BIT_T5    : 0) |
        (temp6Ready ? FSW_BIT_T6    : 0);

    s.wifiConnected = (WiFi.status() == WL_CONNECTED) ? 1 : 0;
    s.uptime_s = millis() / 1000;
    s.mtu = bleMtu;
    s.lastCmd = bleLastCmd;
    s.lastResult = bleLastResult;

    bleStatusChar->setValue((uint8_t*)&s, sizeof(s));

    if (bleClientConnected) {
        bleStatusChar->notify();
    }
}

void bleSendSample(
    unsigned long elapsedTime,
    float temperature1,
    float change1,
    float temperature2,
    float change2,
    float temperature3, float change3,
    float temperature4, float change4,
    float temperature5, float change5,
    float temperature6, float change6,
    float forceN,
    float x,
    float y,
    float z,
    float vibration
) {

    // packet is 76 bytes so the ATT MTU has to be at least 79
    if (!bleClientConnected || bleMtu < 79) {
        return;
    }

    FswTelemetry t;

    t.version = FSW_BLE_VERSION;
    t.running = measurementRunning ? 1 : 0;
    t.seq = bleSeq++;
    t.elapsed_ms = (uint32_t)elapsedTime;

    t.temperature1_C = temperature1;
    t.temp1_change_C = change1;
    t.temperature2_C = temperature2;
    t.temp2_change_C = change2;
    t.temperature3_C = temperature3; t.temp3_change_C = change3;
    t.temperature4_C = temperature4; t.temp4_change_C = change4;
    t.temperature5_C = temperature5; t.temp5_change_C = change5;
    t.temperature6_C = temperature6; t.temp6_change_C = change6;
    t.temperature6_C = temperature6; t.temp6_change_C = change6;
    t.force_N = forceN;
    t.x_ms2 = x;
    t.y_ms2 = y;
    t.z_ms2 = z;
    t.vibration_resultant_ms2 = vibration;

    bleTelemChar->setValue((uint8_t*)&t, sizeof(t));
    bleTelemChar->notify();
}

void setupBLE() {

    uint8_t mac[6];
    esp_read_mac(mac, ESP_MAC_BT);

    char name[24];
    snprintf(
        name, sizeof(name),
        "FSW-Monitor-%02X%02X", mac[4], mac[5]
    );

    NimBLEDevice::init(name);
    NimBLEDevice::setMTU(247);

    NimBLEServer* server = NimBLEDevice::createServer();
    server->setCallbacks(new FswServerCallbacks());

    NimBLEService* service =
        server->createService(FSW_SVC_UUID);

    bleTelemChar = service->createCharacteristic(
        FSW_TELEM_UUID,
        NIMBLE_PROPERTY::NOTIFY
    );

    NimBLECharacteristic* ctrl = service->createCharacteristic(
        FSW_CTRL_UUID,
        NIMBLE_PROPERTY::WRITE | NIMBLE_PROPERTY::WRITE_NR
    );
    ctrl->setCallbacks(new FswControlCallbacks());

    bleStatusChar = service->createCharacteristic(
        FSW_STATUS_UUID,
        NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::NOTIFY
    );

    service->start();

    bleNotifyStatus();      // first status value

    NimBLEAdvertising* adv = NimBLEDevice::getAdvertising();
    adv->addServiceUUID(FSW_SVC_UUID);
    adv->setName(name);
    adv->enableScanResponse(true);
    adv->start();

    Serial.print("BLE advertising as: ");
    Serial.println(name);
}

// called from loop(), runs the command that came from the app
// (same functions as the serial monitor uses)
void processBLECommand() {

    uint8_t command = bleCommand;

    if (command != 0) {

        bleCommand = 0;
        bleLastCmd = command;
        bleLastResult = 0;

        if (command == FSW_CMD_READY) {

            Serial.println("\nBLE COMMAND RECEIVED: READY");

            if (!measurementRunning) {
                captureBaseline();

                if (!measurementRunning) {
                    bleLastResult = 3;   // sensors not ready
                }
            }
        }
        else if (command == FSW_CMD_STOP) {

            Serial.println("\nBLE COMMAND RECEIVED: STOP");

            stopExperiment();
        }

        bleNotifyStatus();
    }

    if (millis() - bleLastStatusTime >= 1000) {

        bleLastStatusTime = millis();
        bleNotifyStatus();
    }
}

// ==================================================
// 27. READ ALL FOUR SENSOR CHANNELS
// ==================================================

void readAllSensors() {

    unsigned long elapsedTime =
        millis() - experimentStartTime;

    // ADXL345
    sensors_event_t event;

    accel.getEvent(&event);

    float x = fabsf(
        event.acceleration.x - baselineX
    );

    float y = fabsf(
        event.acceleration.y - baselineY
    );

    float z = fabsf(
        event.acceleration.z - baselineZ
    );

    float vibration = sqrtf(
        x * x + y * y + z * z
    );

    // HX711 FORCE
    float forceN = NAN;

    if (scale.is_ready()) {

        float massKg = scale.get_units(1);

        forceN = fabsf(
            massKg * GRAVITY
        );
    }

    // MAX6675 SENSOR 1
    float temperature1 = readMAX6675(
        TEMP1_DO,
        TEMP1_CS
    );

    float deltaTemperature1 = NAN;

    if (!isnan(temperature1)) {

        deltaTemperature1 = fabsf(
            temperature1 - baselineTemperature1
        );
    }

    // MAX6675 SENSOR 2
    float temperature2 = readMAX6675(
        TEMP2_DO,
        TEMP2_CS
    );

    float deltaTemperature2 = NAN;

    if (!isnan(temperature2)) {

        deltaTemperature2 = fabsf(
            temperature2 - baselineTemperature2
        );
    }

    float temperature3 = readMAX6675(TEMP3_DO, TEMP3_CS);
    float deltaTemperature3 = isnan(temperature3) ? NAN : fabsf(temperature3 - baselineTemperature3);
    float temperature4 = readMAX6675(TEMP4_DO, TEMP4_CS);
    float deltaTemperature4 = isnan(temperature4) ? NAN : fabsf(temperature4 - baselineTemperature4);
    float temperature5 = readMAX6675(TEMP5_DO, TEMP5_CS);
    float deltaTemperature5 = isnan(temperature5) ? NAN : fabsf(temperature5 - baselineTemperature5);
    float temperature6 = readMAX6675(TEMP6_DO, TEMP6_CS);
    float deltaTemperature6 = isnan(temperature6) ? NAN : fabsf(temperature6 - baselineTemperature6);

    // UPDATE MAXIMUM VALUES
    if (
        !isnan(forceN) &&
        forceN > maxForce
    ) {
        maxForce = forceN;
    }

    if (vibration > maxVibration) {
        maxVibration = vibration;
    }

    if (
        !isnan(deltaTemperature1) &&
        deltaTemperature1 > maxTemperatureChange1
    ) {
        maxTemperatureChange1 = deltaTemperature1;
    }

    if (
        !isnan(deltaTemperature2) &&
        deltaTemperature2 > maxTemperatureChange2
    ) {
        maxTemperatureChange2 = deltaTemperature2;
    }
    if (!isnan(deltaTemperature6) && deltaTemperature6 > maxTemperatureChange6)
        maxTemperatureChange6 = deltaTemperature6;

    // SERIAL MONITOR OUTPUT
    Serial.println("\n================================");

    Serial.print("TIME: ");
    Serial.print(elapsedTime);
    Serial.println(" ms");

    Serial.println("--------------------------------");

    if (isnan(forceN)) {

        Serial.println("FORCE: HX711 NOT READY");
    }
    else {

        Serial.print("FORCE: +");
        Serial.print(forceN, 3);
        Serial.println(" N");
    }

    Serial.println("--------------------------------");

    Serial.print("X AXIS: +");
    Serial.print(x, 3);
    Serial.println(" m/s2");

    Serial.print("Y AXIS: +");
    Serial.print(y, 3);
    Serial.println(" m/s2");

    Serial.print("Z AXIS: +");
    Serial.print(z, 3);
    Serial.println(" m/s2");

    Serial.print("VIBRATION: +");
    Serial.print(vibration, 3);
    Serial.println(" m/s2");

    Serial.println("--------------------------------");

    if (isnan(temperature1)) {

        Serial.println("TEMPERATURE 1: SENSOR ERROR");
    }
    else {

        Serial.print("TEMPERATURE 1: ");
        Serial.print(temperature1, 2);
        Serial.println(" C");

        Serial.print("TEMP 1 CHANGE: +");
        Serial.print(deltaTemperature1, 2);
        Serial.println(" C");
    }

    Serial.println("--------------------------------");

    if (isnan(temperature2)) {

        Serial.println("TEMPERATURE 2: SENSOR ERROR");
    }
    else {

        Serial.print("TEMPERATURE 2: ");
        Serial.print(temperature2, 2);
        Serial.println(" C");

        Serial.print("TEMP 2 CHANGE: +");
        Serial.print(deltaTemperature2, 2);
        Serial.println(" C");
    }

    Serial.println("--------------------------------");

    // send to the app (bluetooth)
    bleSendSample(
        elapsedTime,
        temperature1,
        deltaTemperature1,
        temperature2,
        deltaTemperature2,
        temperature3, deltaTemperature3,
        temperature4, deltaTemperature4,
        temperature5, deltaTemperature5,
        temperature6, deltaTemperature6,
        forceN,
        x,
        y,
        z,
        vibration
    );

    // TRANSMIT ALL DATA TO PYTHON
    bool success = sendSensorData(
        elapsedTime,
        temperature1,
        deltaTemperature1,
        temperature2,
        deltaTemperature2,
        temperature3, deltaTemperature3,
        temperature4, deltaTemperature4,
        temperature5, deltaTemperature5,
        temperature6, deltaTemperature6,
        forceN,
        x,
        y,
        z,
        vibration
    );

    // server didnt answer and app is connected, so wait before trying wifi again
    if (!success && bleClientConnected && !bleSkipWiFi()) {
        wifiBackoffUntil = millis() + WIFI_BACKOFF_MS;
    }

    Serial.print("SIX CHANNEL WIFI TRANSMISSION: ");

    Serial.println(
        bleSkipWiFi()
            ? "PAUSED (BLE connected, server unreachable)"
            : (success ? "SUCCESS" : "FAILED")
    );

    Serial.println("================================");
}

// ==================================================
// 28. SETUP
// ==================================================

void setup() {

    Serial.begin(115200);
    Serial.setTimeout(100);

    delay(1000);

    Serial.println(
        "\nESP32 FOUR SENSOR WIFI MONITORING SYSTEM"
    );

    // Build Python Flask server URL
    SERVER_URL =
        String("http://") +
        SERVER_IP +
        ":" +
        String(SERVER_PORT);

    Serial.print("Configured Python server: ");
    Serial.println(SERVER_URL);

    // Connect Wi-Fi
    connectWiFi();

    // Initialize sensors
    initializeSensors();

    setupBLE();                          // start bluetooth

    Serial.println("\nSYSTEM INITIALIZATION COMPLETED");

    Serial.println("COMMANDS: READY, STOP, STATUS");

    Serial.println(
        "Using fixed Python server IP: 10.100.239.62"
    );
}

// ==================================================
// 29. MAIN LOOP
// ==================================================

void loop() {

    // Maintain Wi-Fi connection
    maintainNetwork();

    // Serial Monitor commands
    checkSerialCommand();

    // Website commands
    checkServerCommand();

    // commands from the app + send status
    processBLECommand();

    if (!measurementRunning) {
        return;
    }

    unsigned long currentTime = millis();

    if (
        currentTime - lastSampleTime >=
        SAMPLE_INTERVAL
    ) {

        lastSampleTime = currentTime;

        readAllSensors();
    }
}
