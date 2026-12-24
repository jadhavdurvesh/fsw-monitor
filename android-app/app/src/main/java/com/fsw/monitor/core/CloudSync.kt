package com.fsw.monitor.core

import java.io.File

class SessionSummary(
    val fileName: String, val startedMs: Long, val samples: Int, val durationS: Double,
    val maxT1: Double, val maxT2: Double, val maxForce: Double, val maxVib: Double,
)

/**
 * Hook for the shared database (see /supabase and docs/DATABASE.md).
 * Nothing is uploaded yet: the app uses NoCloudSync. Later, write a class that implements this
 * (for example SupabaseSync) and set it on MonitorCore.cloud. No other code has to change.
 */
interface CloudSync {
    fun onSessionSaved(file: File, summary: SessionSummary) {}
    fun onCalibrationChanged(entry: CalHistoryEntry) {}
}

object NoCloudSync : CloudSync
