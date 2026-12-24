package com.fsw.monitor

import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.Insights
import androidx.compose.material.icons.outlined.Sensors
import androidx.compose.material.icons.outlined.Timeline
import androidx.compose.material.icons.outlined.Tune
import androidx.compose.material3.Icon
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import com.fsw.monitor.ui.AnalysisScreen
import com.fsw.monitor.ui.CalibrationScreen
import com.fsw.monitor.ui.FswTheme
import com.fsw.monitor.ui.GraphsScreen
import com.fsw.monitor.ui.LiveScreen
import com.fsw.monitor.ui.SessionsScreen

class MainActivity : ComponentActivity() {
    private val vm: MonitorViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent { FswTheme { AppRoot(vm) } }
    }
}

private class Tab(val label: String, val icon: ImageVector)

@Composable
private fun AppRoot(vm: MonitorViewModel) {
    val tabs = remember {
        listOf(
            Tab("Live", Icons.Outlined.Sensors), Tab("Graphs", Icons.Outlined.Timeline), Tab("Analysis", Icons.Outlined.Insights),
            Tab("Calibrate", Icons.Outlined.Tune), Tab("Sessions", Icons.Outlined.Folder),
        )
    }
    var tab by rememberSaveable { mutableIntStateOf(0) }
    val snack = remember { SnackbarHostState() }
    val window = (LocalContext.current as? ComponentActivity)?.window
    val running = vm.core.running && vm.tick >= 0

    // keep the screen on while recording so Bluetooth / WiFi is not cut off
    DisposableEffect(running) {
        if (running) window?.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        onDispose { window?.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) }
    }
    LaunchedEffect(vm.message) {
        vm.message?.let { snack.showSnackbar(it); vm.message = null }
    }

    Scaffold(
        snackbarHost = { SnackbarHost(snack) },
        bottomBar = {
            NavigationBar {
                tabs.forEachIndexed { i, t ->
                    NavigationBarItem(selected = tab == i, onClick = { tab = i }, icon = { Icon(t.icon, t.label) }, label = { Text(t.label) })
                }
            }
        },
    ) { inner ->
        Box(Modifier.padding(inner)) {
            when (tab) {
                0 -> LiveScreen(vm)
                1 -> GraphsScreen(vm)
                2 -> AnalysisScreen(vm)
                3 -> CalibrationScreen(vm)
                else -> SessionsScreen(vm) { tab = 2 }
            }
        }
    }
}
