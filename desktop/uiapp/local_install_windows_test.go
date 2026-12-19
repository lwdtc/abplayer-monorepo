package uiapp

import (
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/egoist/mygo/ui"

	"ab-player-desktop/internal/adb"
	"ab-player-desktop/internal/apk"
)

// Optional release check. Run the pinned uiapp test executable from a folder
// with signed Quest/PICO APKs and a plugin. Only the USB transport is simulated.
func TestGuideSignedSiblings(t *testing.T) {
	if os.Getenv("ABPLAYER_TEST_LOCAL_APKS") == "" {
		t.Skip("requires signed siblings next to the test executable")
	}
	for _, platform := range []string{"Quest", "PICO"} {
		t.Run(platform, func(t *testing.T) {
			a := newPairingTestApp(t)
			a.settings.OnboardingDone = false
			a.onboard.step = obHeadset
			a.releaseLoading = true
			a.settings.TargetDeviceSerial = "usb"
			pico := platform == "PICO"
			dev := "product:eureka model:Quest_3 device:eureka"
			if pico {
				dev = "product:swan model:B3110 device:swan"
			}
			candidates := a.apkScanner.Discover("", "")
			if len(candidates.For(pico)) == 0 || !candidates.HasPlugin || !a.apkUpdater.HasReleasePin() {
				t.Fatal("expected signed siblings plus a provider and a pinned build")
			}
			want := candidates.For(pico)[0]
			dir := t.TempDir()
			stub, log := filepath.Join(dir, "headset.cmd"), filepath.Join(dir, "installed.txt")
			t.Setenv("ABP_STUB_LOG", log)
			t.Setenv("ABP_STUB_DEVICE", dev)
			t.Setenv("ABP_STUB_VERSION", want.Version)
			t.Setenv("ABP_STUB_CODE", fmt.Sprint(want.VersionCode))
			script := `@echo off
if "%1"=="version" (echo Android Debug Bridge version 1.0.41 & exit /b 0)
if "%1"=="devices" (echo usb device %ABP_STUB_DEVICE% & exit /b 0)
if not "%2"=="usb" exit /b 1
if "%4"=="getprop" (echo Pico & exit /b 0)
if "%3"=="install" (
  if not "%4"=="-r" exit /b 1
  if not "%~x5"==".apk" exit /b 1
  if not exist "%~5" exit /b 1
  >>"%ABP_STUB_LOG%" echo %~z5
  echo Success
  exit /b 0
)
if not "%4"=="dumpsys" exit /b 1
if not exist "%ABP_STUB_LOG%" (
  echo Unable to find package: com.abplayer.vr
  exit /b 0
)
echo Package [com.abplayer.vr]
echo versionName=%ABP_STUB_VERSION%
echo versionCode=%ABP_STUB_CODE%
`
			if err := os.WriteFile(stub, []byte(strings.ReplaceAll(script, "\n", "\r\n")), 0700); err != nil {
				t.Fatal(err)
			}
			a.adbClient = adb.NewClient(stub)
			a.pollHardwareOnce()
			screen := ui.NewTester(a.View(), 820, 540)
			click(t, screen, "继续")
			a.mu.Lock()
			a.releaseLoading = false
			a.releaseInfo = &apk.ReleaseInfo{APKAsset: &apk.ReleaseAsset{VersionCode: 999}}
			a.mu.Unlock()
			a.autoInstallAPK() // delayed lookup must not cause another attempt
			deadline := time.Now().Add(20 * time.Second)
			for {
				v := a.onboardSnapshot()
				if !v.apkBusy && v.apkResult != "" && v.apkProgress < 1 {
					t.Fatal(v.apkResult)
				}
				if !v.apkBusy && v.dev != nil && v.dev.Installed && v.apkProgress == 1 {
					if v.installedFrom == nil || v.installedFrom.Path != want.Path || !a.onboardPageFor(nil, Palette{}, v).primaryOK {
						t.Fatal("wrong selection or guide did not advance", v.installedFrom)
					}
					break
				}
				if time.Now().After(deadline) {
					t.Fatal("local installation did not finish", v.apkStage, v.apkResult, screen.Texts())
				}
				time.Sleep(20 * time.Millisecond)
			}
			trace, err := os.ReadFile(log)
			if err != nil || strings.TrimSpace(string(trace)) != fmt.Sprint(want.Size) {
				t.Fatal("expected one install of the selected file", string(trace), err)
			}
			t.Logf("guide installed %s (%s) via stub", want.Name, want.Version)
		})
	}
}
