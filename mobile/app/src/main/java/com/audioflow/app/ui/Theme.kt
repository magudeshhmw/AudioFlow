package com.audioflow.app.ui

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** Same language as the Windows app: light, blue accent #2F5BFF, white rounded cards on a soft blue-grey page. */
object AfColors {
    val Accent = Color(0xFF2F5BFF)
    val AccentSoft = Color(0xFFE3EDFF)
    val Page = Color(0xFFF4F7FD)
    val Card = Color.White
    val CardBorder = Color(0xFFE3E9F5)
    val TextPrimary = Color(0xFF0F1A3D)
    val TextSecondary = Color(0xFF5B6684)
    val Good = Color(0xFF16A34A)
    val Warn = Color(0xFFE08A00)
    val Bad = Color(0xFFE0313B)
    val Idle = Color(0xFF9AA3B8)
}

@Composable
fun AudioFlowTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = lightColorScheme(
            primary = AfColors.Accent, onPrimary = Color.White, primaryContainer = AfColors.AccentSoft,
            background = AfColors.Page, surface = AfColors.Card, onSurface = AfColors.TextPrimary,
            onSurfaceVariant = AfColors.TextSecondary, surfaceVariant = AfColors.AccentSoft, error = AfColors.Bad,
        ),
        typography = Typography(
            headlineMedium = TextStyle(fontSize = 26.sp, fontWeight = FontWeight.Bold, color = AfColors.TextPrimary),
            titleMedium = TextStyle(fontSize = 16.sp, fontWeight = FontWeight.SemiBold, color = AfColors.TextPrimary),
            bodyMedium = TextStyle(fontSize = 14.sp, color = AfColors.TextPrimary),
            bodySmall = TextStyle(fontSize = 12.5.sp, color = AfColors.TextSecondary),
        ),
        content = content,
    )
}

@Composable
fun AfCard(modifier: Modifier = Modifier, content: @Composable BoxScope.() -> Unit) {
    Card(
        modifier = modifier,
        shape = RoundedCornerShape(20.dp),
        colors = CardDefaults.cardColors(containerColor = AfColors.Card),
        border = androidx.compose.foundation.BorderStroke(1.dp, AfColors.CardBorder),
        elevation = CardDefaults.cardElevation(defaultElevation = 0.dp),
    ) { Box(Modifier.padding(18.dp), content = content) }
}
