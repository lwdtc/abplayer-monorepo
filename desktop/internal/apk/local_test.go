package apk

import (
	"context"
	"errors"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"ab-player-desktop/internal/config"
	"ab-player-desktop/internal/testapk"
)

const (
	questLib = "lib/arm64-v8a/libOVRPlugin.so"
	picoLib  = "lib/arm64-v8a/libPxrPlatform.so"
)

func TestDiscoverLocalAPK(t *testing.T) {
	var scanner LocalScanner
	dir := t.TempDir()
	build := filepath.Join(dir, "Build")
	if err := os.Mkdir(build, 0700); err != nil {
		t.Fatal(err)
	}
	devAPK := filepath.Join(build, "ABPlayer.apk")
	testapk.Write(t, devAPK, config.DefaultAppID, 88, questLib)
	old := filepath.Join(t.TempDir(), "picked.apk")
	testapk.Write(t, old, config.DefaultAppID, 99, questLib)
	for _, tc := range []struct{ remembered, want string }{{"", devAPK}, {old, old}} {
		got := scanner.scan(dir, dir, tc.remembered)
		if len(got.Quest) != 1 || got.Quest[0].Path != tc.want || got.Quest[0].Adjacent || len(got.Pico) != 0 {
			t.Fatal("incorrect manual fallback", got)
		}
	}
	put := func(name, pkg string, code int, libs ...string) string {
		path := filepath.Join(dir, name)
		testapk.Write(t, path, pkg, code, libs...)
		return path
	}
	put("ABPlayer-Release.apk", "com.example.plugin", 500, questLib)
	put("unknown.apk", config.DefaultAppID, 502)
	put("mixed.apk", config.DefaultAppID, 503, picoLib, questLib)
	put("partial.apk.part", config.DefaultAppID, 504, questLib)
	put("ABPlayer-Release-quest.apk", config.DefaultAppID, 30, questLib)
	quest := put("ABPlayer-PICO.apk", config.DefaultAppID, 31, questLib)
	pico := put("Quest 正式版 (2).APK", config.DefaultAppID, 32, picoLib)
	got := scanner.scan(dir, dir, old)
	if len(got.Quest) != 2 || got.Quest[0].Path != quest || got.Quest[1].VersionCode != 30 ||
		!got.Quest[0].Adjacent || len(got.Pico) != 1 || got.Pico[0].Path != pico || !got.Pico[0].Adjacent {
		t.Fatalf("wrong priority or platform: %+v", got)
	}
	if got := scanner.scan("", "", pico); len(got.Quest)+len(got.Pico) != 0 {
		t.Fatal("remembered PICO was offered for automatic or Quest installation")
	}
	scanner.scan(dir, "", "")
	if err := os.WriteFile(quest, []byte("partial"), 0600); err != nil {
		t.Fatal(err)
	}
	if got := scanner.scan(dir, "", ""); len(got.Quest) != 1 || got.Quest[0].VersionCode != 30 {
		t.Fatal("stale inspection retained after file changed", got)
	}
}

func TestVerifiedSibling(t *testing.T) {
	dir := t.TempDir()
	for i, name := range []string{"old.apk", "new.apk", "unsigned.apk"} {
		testapk.Write(t, filepath.Join(dir, name), config.DefaultAppID, i+30, questLib)
	}
	var scanner LocalScanner
	candidates := scanner.scan(dir, "", "").Quest
	u := NewUpdater()
	u.certPin = strings.Repeat("a", 64)
	u.signer = func(path string) (string, error) {
		if filepath.Base(path) == "unsigned.apk" {
			return strings.Repeat("b", 64), nil
		}
		return u.certPin, nil
	}
	got, err := u.VerifiedSibling(t.Context(), candidates, false, 0)
	if err != nil || got.Name != "new.apk" {
		t.Fatal("expected highest trusted build", got, err)
	}
	for _, tc := range []struct {
		pico bool
		code int
	}{{true, 0}, {false, 31}, {false, 32}} {
		if _, err := u.VerifiedSibling(t.Context(), candidates, tc.pico, tc.code); err == nil {
			t.Fatal("accepted another platform, reinstall or downgrade", tc)
		}
	}
	ctx, cancel := context.WithCancel(t.Context())
	cancel()
	if _, err := u.VerifiedSibling(ctx, candidates, false, 0); !errors.Is(err, context.Canceled) {
		t.Fatal("cancel ignored", err)
	}
	got.Adjacent = false
	if _, err := u.VerifiedSibling(t.Context(), []LocalAPK{got}, false, 0); err == nil {
		t.Fatal("accepted remembered path")
	}
	u.certPin = ""
	if _, err := u.VerifiedSibling(t.Context(), candidates, false, 0); err == nil {
		t.Fatal("unattended install without a trusted pin")
	}
}

func TestNumberedDownloads(t *testing.T) {
	dir := t.TempDir()
	for i, name := range []string{"头显安装包.apk.1", "file.1.apk", "app.APK.2", "renamed.1", "copy.apk.1.1",
		"partial.apk.part", "partial.apk.crdownload", "text.apk.exe", "archive.7z"} {
		testapk.Write(t, filepath.Join(dir, name), config.DefaultAppID, 30+i, questLib)
	}
	var scanner LocalScanner
	if got := scanner.scan(dir, "", ""); len(got.Quest) != 5 || got.Quest[0].VersionCode != 34 {
		t.Fatalf("wrong download suffix handling: %+v", got)
	}
}

// The release gate can supply a directory containing the actual renamed
// Quest and PICO packages, a provider, and older versions.
func TestLocalReleaseFolder(t *testing.T) {
	dir := os.Getenv("ABPLAYER_TEST_LOCAL_APKS")
	if dir == "" {
		t.Skip("optional folder with signed APKs")
	}
	var scanner LocalScanner
	snapshot := scanner.scan(dir, "", "")
	if !snapshot.HasPlugin {
		t.Fatal("provider not detected")
	}
	for _, pico := range []bool{false, true} {
		matches := snapshot.For(pico)
		got, err := NewUpdater().VerifiedSibling(t.Context(), matches, pico, 0)
		if err != nil || got.VersionCode != matches[0].VersionCode {
			t.Fatalf("pico=%t, matches=%v, err=%v", pico, matches, err)
		}
		t.Logf("pico=%t, selected %s (%s) from %d matching packages", pico, got.Name, got.Version, len(matches))
	}
}
