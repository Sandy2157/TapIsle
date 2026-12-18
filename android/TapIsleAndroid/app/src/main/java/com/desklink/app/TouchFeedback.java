package com.desklink.app;

import android.content.Context;
import android.media.AudioAttributes;
import android.os.Build;
import android.os.VibrationAttributes;
import android.os.VibrationEffect;
import android.os.Vibrator;
import android.os.VibratorManager;
import android.provider.Settings;
import android.view.View;

/** Short touch pulses for custom controls where OEM widget effects may be silent. */
final class TouchFeedback {
    private TouchFeedback() {}

    static final int SYSTEM = 0, INDEPENDENT = 1, OFF = 2;

    static int mode(Context context) {
        int value = context.getSharedPreferences("appearance", Context.MODE_PRIVATE).getInt("vibrationMode", SYSTEM);
        return value == INDEPENDENT || value == OFF ? value : SYSTEM;
    }

    static void setMode(Context context, int mode) {
        context.getSharedPreferences("appearance", Context.MODE_PRIVATE).edit().putInt("vibrationMode", mode).apply();
    }

    enum Result { SENT, SYSTEM_FEEDBACK, DISABLED, NO_MOTOR, FAILED }

    private static Vibrator motor(Context context) {
        if (Build.VERSION.SDK_INT >= 31) {
            VibratorManager manager = context.getSystemService(VibratorManager.class);
            if (manager != null) {
                Vibrator main = manager.getDefaultVibrator();
                if (main != null && main.hasVibrator()) return main;
                for (int id : manager.getVibratorIds()) {
                    Vibrator individual = manager.getVibrator(id);
                    if (individual != null && individual.hasVibrator()) return individual;
                }
            }
        }
        Vibrator legacy = context.getSystemService(Vibrator.class);
        return legacy != null && legacy.hasVibrator() ? legacy : null;
    }

    @SuppressWarnings("deprecation")
    static Result pulse(View view, int kind) {
        Context context = view.getContext();
        int mode = mode(context);
        if (mode == OFF) return Result.DISABLED;
        boolean independent = mode == INDEPENDENT;
        boolean hold = kind == android.view.HapticFeedbackConstants.LONG_PRESS;
        try {
            if (!independent && !view.isHapticFeedbackEnabled()) return Result.DISABLED;
            // From Android 13 the vibration service applies the user's touch settings.
            // The legacy flag may be stale, including on devices with a working motor.
            if (!independent && Build.VERSION.SDK_INT < 33 && Settings.System.getInt(context.getContentResolver(),
                    Settings.System.HAPTIC_FEEDBACK_ENABLED, 1) == 0) return Result.DISABLED;
            Vibrator v = motor(context);
            if (v == null) return Result.NO_MOTOR;
            VibrationEffect effect = VibrationEffect.createOneShot(hold ? 42 : 22,
                    v.hasAmplitudeControl() ? (hold ? 230 : 165) : VibrationEffect.DEFAULT_AMPLITUDE);
            if (Build.VERSION.SDK_INT >= 33) {
                // Opt-in vibrations accompany the animated lens and remote controls.
                // Use normal media rules, without bypass flags or notification privileges.
                int usage = independent ? VibrationAttributes.USAGE_MEDIA : VibrationAttributes.USAGE_TOUCH;
                v.vibrate(effect, VibrationAttributes.createForUsage(usage));
            } else {
                v.vibrate(effect, new AudioAttributes.Builder()
                        .setUsage(independent ? AudioAttributes.USAGE_MEDIA : AudioAttributes.USAGE_ASSISTANCE_SONIFICATION)
                        .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build());
            }
            return Result.SENT;
        } catch (RuntimeException ignored) {
            try {
                if (view.performHapticFeedback(kind)) return Result.SYSTEM_FEEDBACK;
            } catch (RuntimeException unavailable) {
                // Some vendors report no haptic service on tablets.
            }
            return Result.FAILED;
        }
    }
}

