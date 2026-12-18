package com.desklink.app;

import java.io.IOException;
import java.io.InputStreamReader;
import java.net.HttpURLConnection;
import java.net.URL;
import org.json.JSONArray;
import org.json.JSONObject;

final class ReleaseCheck {
    static final String REPO = "https://github.com/Sandy2157/TapIsle/releases/";
    static final String API = "https://api.github.com/repos/Sandy2157/TapIsle/releases/latest";

    static final class Result {
        final String tag, version, notes, apk;
        final boolean pageOnly;

        Result(String tag, String notes, String apk, boolean pageOnly) {
            this.tag = tag;
            this.version = tag.replaceFirst("^[vV]", "");
            this.notes = notes;
            this.apk = apk;
            this.pageOnly = pageOnly;
        }
    }

    interface Open { HttpURLConnection connect(String url) throws IOException; }

    static Result latest(Open open) throws Exception {
        try {
            return request(open, false);
        } catch (Exception apiError) {
            // A blocked API host, malformed response or exhausted quota must not
            // prevent checking the official release redirect on github.com.
            try {
                return request(open, true);
            } catch (Exception webError) {
                webError.addSuppressed(apiError);
                throw webError;
            }
        }
    }

    private static Result request(Open open, boolean page) throws Exception {
        HttpURLConnection conn = open.connect(page ? REPO + "latest" : API);
        try {
            conn.setUseCaches(false);
            conn.setInstanceFollowRedirects(false);
            conn.setRequestProperty("User-Agent", "TapIsle/" + Protocol.VERSION);
            if (!page) conn.setRequestProperty("Accept", "application/vnd.github+json");
            conn.setConnectTimeout(5000);
            conn.setReadTimeout(6000);
            int code = conn.getResponseCode();
            if (page && (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)) {
                String location = conn.getHeaderField("Location");
                if (location == null) throw new IOException("redirect");
                String dest = new URL(new URL(REPO + "latest"), location).toExternalForm();
                String prefix = REPO + "tag/";
                if (!dest.startsWith(prefix)) throw new IOException("redirect");
                return new Result(validate(dest.substring(prefix.length())), "", null, true);
            }
            if (page || code != 200) throw new IOException("HTTP " + code);
            StringBuilder json = new StringBuilder();
            try (InputStreamReader input = new InputStreamReader(conn.getInputStream(), "UTF-8")) {
                char[] buf = new char[4096];
                int n;
                while ((n = input.read(buf)) != -1) {
                    if (json.length() + n > 1048576) throw new IOException("size");
                    json.append(buf, 0, n);
                }
            }
            JSONObject data = new JSONObject(json.toString());
            String tag = validate(data.optString("tag_name", ""));
            JSONArray assets = data.optJSONArray("assets");
            String apk = null;
            if (assets != null) {
                for (int i = 0; i < assets.length(); i++) {
                    JSONObject item = assets.optJSONObject(i);
                    if (item == null) continue;
                    String name = item.optString("name", "");
                    String url = item.optString("browser_download_url", "");
                    if (accepts(tag, name, url)) {
                        apk = url;
                        if (name.startsWith("TapIsle-")) break;
                    }
                }
            }
            return new Result(tag, data.optString("body", ""), apk, false);
        } finally {
            conn.disconnect();
        }
    }

    static String validate(String tag) throws IOException {
        if (!tag.matches("[vV]?[0-9]{1,9}(\\.[0-9]{1,9}){1,3}")) throw new IOException("tag");
        return tag;
    }

    static boolean accepts(String tag, String name, String url) {
        return ("TapIsle-android.apk".equals(name) || "KeyDeck-android.apk".equals(name))
                && url.equals(REPO + "download/" + tag + "/" + name);
    }

    static int compareVersions(String a, String b) {
        String[] x = a.split("\\.");
        String[] y = b.split("\\.");
        int n = Math.max(x.length, y.length);
        for (int i = 0; i < n; i++) {
            int left = 0, right = 0;
            try { if (i < x.length) left = Integer.parseInt(x[i].trim()); } catch (Exception ignored) { }
            try { if (i < y.length) right = Integer.parseInt(y[i].trim()); } catch (Exception ignored) { }
            if (left != right) return left < right ? -1 : 1;
        }
        return 0;
    }
}

