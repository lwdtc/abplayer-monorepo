package apk

import (
	"bytes"
	"context"
	"errors"
	"os"
	"path/filepath"
	"runtime"
	"strings"
	"testing"

	"ab-player-desktop/internal/adb"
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
		player, err := adb.InspectPlayerAPK(path)
		if err != nil {
			t.Fatal(err)
		}
		if player.VersionCode == 32 {
			return strings.Repeat("b", 64), nil
		}
		return u.certPin, nil
	}
	got, err := u.VerifiedSibling(t.Context(), candidates, false, 0)
	if err != nil || got.Source.Name != "new.apk" {
		t.Fatal("expected highest trusted build", got, err)
	}
	defer got.Close()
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
	remembered := got.Source
	remembered.Adjacent = false
	if _, err := u.VerifiedSibling(t.Context(), []LocalAPK{remembered}, false, 0); err == nil {
		t.Fatal("accepted remembered path")
	}
	u.certPin = ""
	if _, err := u.VerifiedSibling(t.Context(), candidates, false, 0); err == nil {
		t.Fatal("unattended install without a trusted pin")
	}
}

func TestVerifiedCopyIsInstalledUnchanged(t *testing.T) {
	for _, tc := range []struct {
		name, lib string
		download  bool
	}{{"Quest.apk", questLib, false}, {"PICO.apk.1", picoLib, false}, {"download.apk", questLib, true}} {
		t.Run(tc.name, func(t *testing.T) {
			dir := t.TempDir()
			original := filepath.Join(dir, tc.name)
			testapk.Write(t, original, config.DefaultAppID, 42, tc.lib)
			want, err := os.ReadFile(original)
			if err != nil {
				t.Fatal(err)
			}
			u := NewUpdater()
			u.certPin = strings.Repeat("a", 64)
			var signedPath string
			u.signer = func(path string) (string, error) {
				signedPath = path
				if path == original || filepath.Ext(path) != ".apk" {
					t.Fatal("not an independent install path", path)
				}
				// Simulate the downloader replacing the original in place just
				// after signature verification. A hard link would change too.
				if err := os.WriteFile(original, []byte("replaced"), 0600); err != nil {
					t.Fatal(err)
				}
				return u.certPin, nil
			}
			var verified *VerifiedAPK
			if tc.download {
				sum, err := sha256File(original)
				if err != nil {
					t.Fatal(err)
				}
				verified, err = u.VerifiedDownload(t.Context(), original, &ReleaseAsset{SHA256: sum})
				if err != nil {
					t.Fatal(err)
				}
			} else {
				var scanner LocalScanner
				pico := tc.lib == picoLib
				verified, err = u.VerifiedSibling(t.Context(), scanner.scan(dir, "", "").For(pico), pico, 0)
				if err != nil {
					t.Fatal(err)
				}
			}
			path := verified.InstallPath()
			if path != signedPath || verified.Source.Path != original {
				t.Fatal("lost source or installed a different file")
			}
			if runtime.GOOS == "windows" {
				if f, err := os.OpenFile(path, os.O_WRONLY, 0); err == nil {
					f.Close()
					t.Error("verified copy still writable")
				}
				if err := os.Rename(path, path+".other"); err == nil {
					t.Error("verified copy could be renamed")
				}
			}
			got, err := os.ReadFile(path)
			if err != nil || !bytes.Equal(got, want) {
				t.Error("installer did not receive verified bytes", err)
			}
			if err := verified.Close(); err != nil {
				t.Fatal(err)
			}
			if _, err := os.Stat(path); !errors.Is(err, os.ErrNotExist) {
				t.Error("installation left a copy behind", err)
			}
			if got, err := os.ReadFile(original); err != nil || string(got) != "replaced" {
				t.Error("installer modified the user's download")
			}
		})
	}
}

func TestVerifiedSiblingDiscardsRejectedAndCanceledCopies(t *testing.T) {
	dir := t.TempDir()
	testapk.Write(t, filepath.Join(dir, "update.apk"), config.DefaultAppID, 42, picoLib)
	var scanner LocalScanner
	candidates := scanner.scan(dir, "", "").Pico
	u := NewUpdater()
	u.certPin = strings.Repeat("a", 64)
	for _, canceled := range []bool{false, true} {
		ctx, cancel := context.WithCancel(t.Context())
		var copyPath string
		u.signer = func(path string) (string, error) {
			copyPath = path
			if canceled {
				cancel()
				return u.certPin, nil
			}
			return "", errors.New("invalid")
		}
		_, err := u.VerifiedSibling(ctx, candidates, true, 41)
		cancel()
		if err == nil || errors.Is(err, context.Canceled) != canceled || copyPath == "" {
			t.Fatal(canceled, err, copyPath)
		}
		if _, err := os.Stat(copyPath); !errors.Is(err, os.ErrNotExist) {
			t.Fatal("rejected copy left behind", err)
		}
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
		if err != nil || got.Source.VersionCode != matches[0].VersionCode {
			t.Fatalf("pico=%t, matches=%v, err=%v", pico, matches, err)
		}
		defer got.Close()
		t.Logf("pico=%t, selected %s (%s) from %d matching packages", pico, got.Source.Name, got.Source.Version, len(matches))
	}
}
