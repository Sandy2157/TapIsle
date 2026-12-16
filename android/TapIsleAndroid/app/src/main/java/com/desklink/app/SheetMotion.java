package com.desklink.app;

/** Coordinates are screen pixels. Positive velocity means downward. */
final class SheetMotion {
    private SheetMotion() {}

    static int height(float start, float dy, int available) {
        return Math.max(0, Math.min(available, Math.round(start - dy)));
    }

    static int rubber(float raw, int limit) {
        if(raw <= limit) return Math.max(0, Math.round(raw));
        float stretch = limit * .034f;
        return limit + Math.round(stretch * (raw-limit) / (stretch*2 + raw-limit));
    }

    static int anchor(int h, int limit, int low, int initial, float speed, float density) {
        low = Math.min(limit, low);
        int best = Math.min(limit, Math.max(low, h));
        boolean fling = Math.abs(speed) > 290*density;
        float projected = h - speed * .17f;
        float distance = fling ? Float.MAX_VALUE : 15*density;
        for (int point : new int[]{low, Math.round(limit*.58f), initial, limit}) {
            if(point < low || point > limit) continue;
            if(fling && (point-h)*speed >= 0) continue;
            float d = Math.abs(point-projected);
            if(d < distance){ distance=d; best=point; }
        }
        return best;
    }

    static boolean dismiss(int visible, int threshold, float velocity, float density, float dy, int slop) {
        return visible <= threshold || (dy > slop && velocity > 1100f * density);
    }

    static float remaining(float t) {
        float r = 1 - t;
        return r * r * r;
    }

    static int swipe(int current, int count, float dx, int width, long ms, int slop, float density) {
        float distance = Math.abs(dx);
        if (distance < 2*slop || (distance < width*.22f && distance < .72f*density*ms))
            return current;
        return Math.max(0,Math.min(count-1,current + (dx < 0 ? 1 : -1)));
    }

    static float pressure(float overscroll, float half) {
        float x = Math.min(1f, Math.abs(overscroll)/Math.max(1f,half));
        return Math.copySign(x*(2-x),overscroll);
    }

    static float lensScale(float distance, float half, float intensity) {
        float x = Math.max(0f,1f-Math.abs(distance)/Math.max(1f,1.65f*half));
        return 1f + (.069f+.028f*intensity)*x*x*(3-2*x);
    }

    static int section(float x, int width, int count) {
        return Math.min(count - 1, Math.max(0, (int)(x * count / Math.max(1, width))));
    }
}
