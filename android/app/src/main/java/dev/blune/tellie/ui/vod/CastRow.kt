package dev.blune.tellie.ui.vod

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.tv.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil.compose.AsyncImage
import dev.blune.tellie.data.catalogue.CastMember
import dev.blune.tellie.data.catalogue.initials
import dev.blune.tellie.ui.theme.LocalTheme

/** A film's people in one line, as many as fit: picture (initials without one), name, role. Nothing in it takes the focus. */
@Composable
internal fun CastRow(people: List<CastMember>, modifier: Modifier = Modifier) {
    val ink = LocalTheme.current.colors.text
    val muted = LocalTheme.current.colors.muted
    BoxWithConstraints(modifier) {
        val fits = (maxWidth / 84.dp).toInt().coerceAtLeast(1)
        Row {
            people.take(fits).forEach { person ->
                Column(Modifier.width(84.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                    Box(Modifier.size(56.dp).clip(CircleShape).background(ink.copy(alpha = 0.12f)), contentAlignment = Alignment.Center) {
                        Text(initials(person.name), fontSize = 14.sp, fontWeight = FontWeight.SemiBold, color = ink)
                        person.photo?.let { AsyncImage(it, null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize()) }
                    }
                    Text(person.name, fontSize = 11.sp, color = ink, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 6.dp, start = 3.dp, end = 3.dp))
                    person.role?.let { Text(it, fontSize = 9.5.sp, color = muted, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(horizontal = 3.dp)) }
                }
            }
        }
    }
}
