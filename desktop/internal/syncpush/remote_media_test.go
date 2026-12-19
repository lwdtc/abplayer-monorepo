package syncpush

import (
	"bytes"
	"context"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestValidateRemoteBaseURLAndAuthMatrix(t *testing.T) {
	cases := []struct {
		raw  string
		ok   bool
		want string
	}{
		{"https://example.com:443/emby/", true, "https://example.com/emby"},
		{"http://192.0.2.10:8096", true, "http://192.0.2.10:8096"},
		{"198.51.100.2:5244/dav//sub/", true, "http://198.51.100.2:5244/dav/sub"},
		{"http://user:pass@192.0.2.10:8096", false, ""},
		{"http://192.0.2.10:8096/emby/../etc", false, ""},
		{"http://192.0.2.10:8096/emby?x=1", false, ""},
		{"ftp://192.0.2.10/dav", false, ""},
	}
	for _, tc := range cases {
		got, ok := ValidateRemoteBaseURL(tc.raw)
		if ok != tc.ok || (ok && got != tc.want) {
			t.Fatalf("ValidateRemoteBaseURL(%q) = (%q, %v), want (%q, %v)", tc.raw, got, ok, tc.want, tc.ok)
		}
	}
	if !IsAllowedCloudAuth("webdav", "none") || !IsAllowedCloudAuth("webdav", "basic") || IsAllowedCloudAuth("webdav", "pkce") {
		t.Fatal("unexpected webdav auth matrix")
	}
	if !IsAllowedCloudAuth("115_open", "pkce") || IsAllowedCloudAuth("115_open", "basic") {
		t.Fatal("unexpected 115 auth matrix")
	}
	if !IsAllowedEmbyAuth("emby", "token") || !IsAllowedEmbyAuth("jellyfin", "api_key") || IsAllowedEmbyAuth("plex", "token") {
		t.Fatal("unexpected emby auth matrix")
	}
}

func TestFitsPairingPayloadLimitChecksUTF8AndUTF16(t *testing.T) {
	if !FitsPairingPayloadLimit(bytes.Repeat([]byte("a"), MaxPairingPayloadBytes)) {
		t.Fatal("exact 64KB ASCII should fit")
	}
	if FitsPairingPayloadLimit(bytes.Repeat([]byte("a"), MaxPairingPayloadBytes+1)) {
		t.Fatal("64KB+1 ASCII must fail")
	}
	cjk := []byte(strings.Repeat("中", 22000))
	if FitsPairingPayloadLimit(cjk) {
		t.Fatal("66KB UTF-8 CJK payload must fail")
	}
}

func TestStartPairingRemoteMediaOnlyAndOversizeAndLegacyAck(t *testing.T) {
	enabled := false
	sess, err := StartPairing("127.0.0.1", "127.0.0.1", ConfigPayload{
		DesktopID:         "9f8e7d6c-5b4a-4321-9876-abcdef012345",
		DesktopName:       "TEST-PC",
		CloudDriveEnabled: &enabled,
	}, 2*time.Second)
	if err != nil {
		t.Fatalf("toggle-only cloud drive pairing should succeed: %v", err)
	}
	sess.Close()

	// Oversize payload (>64KB) must be rejected before starting.
	var bigDrives []CloudDrivePayload
	for i := 0; i < 16; i++ {
		bigDrives = append(bigDrives, CloudDrivePayload{
			ID:       "00000000-0000-4000-8000-0000000000" + string(rune('a'+i)) + "1",
			Kind:     "webdav",
			Name:     strings.Repeat("n", 60),
			BaseURL:  "https://example.com/dav/" + strings.Repeat("p", 300),
			AuthMode: "basic",
			Secret:   strings.Repeat("s", 4090),
		})
	}
	if _, err := StartPairing("127.0.0.1", "127.0.0.1", ConfigPayload{
		DesktopID:   "9f8e7d6c-5b4a-4321-9876-abcdef012345",
		DesktopName: "TEST-PC",
		CloudDrives: bigDrives,
	}, 2*time.Second); err == nil {
		t.Fatal("expected oversize payload to be rejected")
	}

	// Mixed payload -> legacy v2 ACK missing cloud_drive reports partial upgrade hint instead of invalid_ack.
	mixed, err := StartPairing("127.0.0.1", "127.0.0.1", ConfigPayload{
		DesktopID:         "9f8e7d6c-5b4a-4321-9876-abcdef012345",
		DesktopName:       "TEST-PC",
		AvmOrigin:         "http://192.0.2.1:18770",
		CloudDriveEnabled: &enabled,
	}, 5*time.Second)
	if err != nil {
		t.Fatalf("StartPairing mixed failed: %v", err)
	}
	defer mixed.Close()

	ackBody, _ := json.Marshal(map[string]any{
		"protocol_version": 2,
		"session_id":       mixed.SessionID,
		"desktop_id":       "9f8e7d6c-5b4a-4321-9876-abcdef012345",
		"ok":               true,
		"status":           "applied",
		"results": map[string]any{
			"avm":      map[string]any{"requested": true, "saved": true, "verified": true},
			"spatial":  map[string]any{"requested": false, "saved": false, "verified": false},
			"bilibili": map[string]any{"requested": false, "saved": false, "verified": false},
		},
	})
	got := mixed.validate(ackBody)
	if got.OK || got.Status != "partial" || got.Results.CloudDrive == nil || !strings.Contains(got.Results.CloudDrive.Message, "升级") {
		t.Fatalf("expected partial with upgrade hint for missing cloud_drive ack, got %+v (cd=%+v)", got, got.Results.CloudDrive)
	}
}

func TestEmbyPasswordExchangedToTokenAndVaultRefusesCorruptOverwrite(t *testing.T) {
	tmp := t.TempDir()
	t.Setenv("ABPLAYER_DATA_DIR", tmp)

	// Corrupt vault file must refuse overwrite.
	corruptPath := filepath.Join(tmp, "config", "cloud_drives.dpapi")
	if err := os.MkdirAll(filepath.Dir(corruptPath), 0o700); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(corruptPath, []byte("not-valid-dpapi-bytes"), 0o600); err != nil {
		t.Fatal(err)
	}
	if _, err := SaveCloudDriveSecret("id-1", "webdav", "https://example.com/dav", "basic", "pw"); err == nil {
		t.Fatal("expected SaveCloudDriveSecret to refuse overwriting unreadable vault")
	}

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch r.URL.Path {
		case "/emby/System/Info/Public":
			_, _ = w.Write([]byte(`{"ProductName":"Emby Server","ServerName":"Living Room"}`))
		case "/emby/Users/AuthenticateByName":
			_, _ = w.Write([]byte(`{"AccessToken":"tok-exchanged","User":{"Id":"u-42"}}`))
		default:
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()

	res, err := AuthenticateAndProbeEmby(context.Background(), EmbyServerPayload{
		ID:       "srv-1",
		Kind:     "emby",
		BaseURL:  srv.URL + "/emby",
		AuthMode: "password",
		Username: "alice",
		Secret:   "raw-pass",
	}, "dev-1")
	if err != nil {
		t.Fatalf("AuthenticateAndProbeEmby failed: %v", err)
	}
	if res.AuthMode != "token" || res.Secret != "tok-exchanged" || res.UserID != "u-42" || res.ServerName != "Living Room" {
		t.Fatalf("unexpected emby exchange result: %+v", res)
	}
}
