package dev.blune.tellie.player

import android.media.audiofx.LoudnessEnhancer

/** Makes one audio session louder than full volume. */
interface VolumeBooster {
    fun setGain(millibels: Int)
    fun release()
}

/** Android's own loudness effect, which holds peaks down as it raises the rest. Throws where a box doesn't allow it. */
class LoudnessBooster(audioSessionId: Int) : VolumeBooster {
    private val effect = LoudnessEnhancer(audioSessionId)
    override fun setGain(millibels: Int) {
        effect.setTargetGain(millibels)
        effect.enabled = true
    }
    override fun release() = effect.release()
}
