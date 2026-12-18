package com.desklink.app;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Paths;

/** Standalone JVM tests. Put org.json on the test classpath, never in the APK. */
public final class ReleaseCheckTest {
    static final class Response extends HttpURLConnection {
        final int status;
        final String value;
        boolean closed;
        Response(int status, String value) throws Exception {
            super(new URL(ReleaseCheck.API));
            this.status = status;
            this.value = value;
        }
        public void disconnect() { closed = true; }
        public void connect() {}
        public boolean usingProxy() { return false; }
        public int getResponseCode() throws IOException {
            require(!getInstanceFollowRedirects() && getConnectTimeout() > 0 && getReadTimeout() > 0);
            if (status == -1) throw new SocketTimeoutException();
            return status;
        }
        public InputStream getInputStream() {
            return new ByteArrayInputStream(value.getBytes(StandardCharsets.UTF_8));
        }
        public String getHeaderField(String key) { return "Location".equals(key) ? value : null; }
    }

    static void require(boolean ok) { if (!ok) throw new AssertionError(); }

    static ReleaseCheck.Result run(Response api, Response page) throws Exception {
        try {
            return ReleaseCheck.latest(url -> {
                if (ReleaseCheck.API.equals(url)) return api;
                require(page != null && url.equals(ReleaseCheck.REPO + "latest"));
                return page;
            });
        } finally {
            require(api.closed && (page == null || page.closed));
        }
    }

    public static void main(String[] args) throws Exception {
        String apk = ReleaseCheck.REPO + "download/v1.0.3/TapIsle-android.apk";
        String json = "{\"tag_name\":\"v1.0.3\",\"assets\":[{\"name\":\"TapIsle-android.apk\",\"browser_download_url\":\"" + apk + "\"}]}";
        require(apk.equals(run(new Response(200, json), null).apk));
        require(run(new Response(200, json.replace("github.com", "example.net")), null).apk == null);
        for (int status : new int[]{403, 404, 429, 500, -1, 200}) {
            ReleaseCheck.Result r = run(new Response(status, "<html>"),
                    new Response(302, "/Sandy2157/TapIsle/releases/tag/v1.0.10"));
            require(r.pageOnly && r.apk == null && ReleaseCheck.compareVersions(r.version,"1.0.2") > 0);
        }
        String tag = ReleaseCheck.REPO + "tag/v1.0.2";
        require("1.0.2".equals(run(new Response(200, "{}"), new Response(302, tag)).version));
        for (String bad : new String[]{null, tag + "/bad", tag.replace("https:", "http:"),
                tag.replace("github.com", "github.com.example.net"), tag + "?query"}) {
            try {
                run(new Response(403, ""), new Response(302, bad));
                throw new AssertionError();
            } catch (IOException expected) { require(expected.getSuppressed().length == 1); }
        }
        if (args.length == 1) {
            String live = new String(Files.readAllBytes(Paths.get(args[0])), StandardCharsets.UTF_8);
            ReleaseCheck.Result release = run(new Response(200, live), null);
            System.out.println("Stable tag " + release.tag + ", APK link validated: " + (release.apk != null));
        }
        System.out.println("PASS API, asset validation, redirects, timeout, malformed JSON, HTTP errors");
    }
}
