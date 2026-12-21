package uiapp

import (
	"strings"
	"testing"
	"time"

	"github.com/egoist/mygo/ui"

	"ab-player-desktop/internal/adb"
	"ab-player-desktop/internal/apk"
)

func swanDevice() adb.Device {
	return adb.Device{Serial: "swan", State: "device", Model: "B3110", Product: "swan", Hardware: "swan", Brand: "Pico"}
}

func TestHeadsetSuccessFeedbackExpiresIndependently(t *testing.T) {
	a := newPairingTestApp(t)
	a.tab = TabSync
	a.devices = []adb.Device{swanDevice()}
	a.devices[0].Installed = true
	screen := ui.NewTester(a.View(), 960, 650)
	a.nowFunc = screen.Now
	a.apkProgress = 1
	a.apkProgressUntil = screen.Now().Add(headsetSuccessDuration)
	a.apkLastResult = "已核验 com.abplayer.vr"
	screen.Frame()
	screen.Advance(2 * time.Second)

	const opened = "已在浏览器打开 http://127.0.0.1:49337"
	a.extRelaySerial, a.extRelayLocalPort = "swan", 49337
	a.setPluginSuccessLocked(opened)
	screen.Frame()
	screen.Advance(2999 * time.Millisecond)
	if !screen.HasText("100%") || !screen.HasText(opened) {
		t.Fatal("feedback vanished early", screen.Texts())
	}
	screen.Advance(time.Millisecond)
	if screen.HasText("100%") || !screen.HasText(opened) {
		t.Fatal("install deadline affected newer login", screen.Texts())
	}
	screen.Advance(2 * time.Second)
	if screen.HasText(opened) || !screen.HasText(a.apkLastResult) || a.onboardSnapshot().apkProgress != 1 {
		t.Fatal("expected only the transient feedback to expire", screen.Texts())
	}
	if a.extRelaySerial != "swan" || a.extRelayLocalPort != 49337 {
		t.Fatal("dismissing login feedback changed the USB relay")
	}
}

func TestExpiredSuccessDoesNotHideNewWorkOrFailure(t *testing.T) {
	a := newPairingTestApp(t)
	a.tab = TabSync
	screen := ui.NewTester(a.View(), 960, 650)
	a.nowFunc = screen.Now
	a.setPluginSuccessLocked("已打开登录页")
	a.apkProgressUntil = screen.Now().Add(headsetSuccessDuration)
	screen.Frame()
	a.extPluginBusy, a.extPluginOK, a.extPluginStatus = true, false, "正在安装插件"
	screen.Frame()
	screen.Advance(6 * time.Second)
	if !screen.HasText("正在安装插件") {
		t.Fatal(screen.Texts())
	}
	a.extPluginBusy, a.extPluginStatus = false, "插件安装失败"
	a.apkProgress, a.apkLastResult = .35, "下载失败"
	screen.Frame()
	screen.Advance(6 * time.Second)
	if !screen.HasText("插件安装失败") || !screen.HasText("下载失败") || !screen.HasText("35%") {
		t.Fatal(screen.Texts())
	}
}

func TestSpaceProInstallGuide(t *testing.T) {
	a := newPairingTestApp(t)
	a.settings.OnboardingDone = false
	a.onboard.step = obHeadset
	a.devices = []adb.Device{swanDevice()}
	a.releaseInfo = &apk.ReleaseInfo{TagName: "Quest-release", APKAsset: &apk.ReleaseAsset{VersionCode: 24}}
	a.localAPKs.Quest = []apk.LocalAPK{{Name: "ABPlayer-Release.apk", Adjacent: true}}
	screen := ui.NewTester(a.View(), 820, 540)
	if !screen.HasText("PICO Space Pro 已授权") || screen.HasText("B3110") {
		t.Fatal(screen.Texts())
	}
	click(t, screen, "继续")
	if a.onboard.step != obInstall || !a.onboard.pico || !screen.HasText("选择安装包") ||
		screen.HasText("ABPlayer-Release.apk") || screen.HasText("在线下载") || screen.HasText("安装同目录包") {
		t.Fatal(screen.Texts())
	}
	a.localAPKs.Quest = nil
	a.autoInstallAPK() // a release lookup completed after the user selected PICO
	a.DownloadAndInstallReleaseAPK()
	if a.apkBusy || a.onboard.installTried || !strings.Contains(a.notice, "PICO") {
		t.Fatal("PICO routed to Quest updater")
	}
	page := func() onboardPage { return a.onboardPageFor(nil, Palette{}, a.onboardSnapshot()) }
	if page().primaryOK {
		t.Fatal("continued with no installed package")
	}
	a.devices[0].Installed, a.devices[0].AppCode = true, 24
	a.localAPKs.Pico = []apk.LocalAPK{{Name: "ABPlayer-PICO.apk", Adjacent: true}}
	a.releaseLoading = true
	screen.Frame()
	if !page().primaryOK || !screen.HasText("安装同目录包") || !screen.HasText("ABPlayer-PICO.apk") ||
		screen.HasText("头显已是最新版本") || apkCurrent(&a.devices[0], a.releaseInfo) {
		t.Fatal("a Quest lookup affected PICO installation", screen.Texts())
	}
	a.onboard.manualAPK = true
	if page().primaryOK {
		t.Fatal("existing package acknowledged an explicit reinstall")
	}
	a.apkTargetSerial, a.apkTargetPico, a.apkProgress = "swan", true, 1
	if !page().primaryOK {
		t.Fatal("successful local install did not unlock guide")
	}
	a.devices[0] = adb.Device{Serial: "swan", State: "device", Model: "Quest 3", Installed: true}
	if page().primaryOK || a.onboardSnapshot().apkProgress != 0 {
		t.Fatal("a different platform inherited the install result")
	}
}

func TestStaleInstallChoiceDoesNotBecomeAManualPick(t *testing.T) {
	a := newPairingTestApp(t)
	dev := swanDevice()
	a.devices = []adb.Device{dev}
	a.settings.TargetDeviceSerial = dev.Serial
	a.localAPKs.Pico = []apk.LocalAPK{{Path: "current.apk", Adjacent: true}}
	a.installLocalAPK("previous.apk", &dev, false)
	if a.apkBusy || !strings.Contains(a.notice, "安装包列表已变化") {
		t.Fatal("stale direct install bypassed sibling selection", a.notice)
	}
}

func TestSpaceProCanExplicitlyReuseInstalledVersionAfterRejectedUpdate(t *testing.T) {
	a := newPairingTestApp(t)
	a.settings.OnboardingDone = false
	dev := swanDevice()
	dev.Installed, dev.AppVer, dev.AppCode = true, "1.2.5+34", 34
	a.devices = []adb.Device{dev}
	a.settings.TargetDeviceSerial = dev.Serial
	a.onboard = onboardState{step: obInstall, serial: dev.Serial, pico: true, installTried: true, skipLibrary: true}
	a.localAPKs.Pico = []apk.LocalAPK{{Name: "PICO.apk", Version: "1.2.5+35", VersionCode: 35, Adjacent: true}}
	a.apkTargetSerial, a.apkTargetPico = dev.Serial, true
	a.apkLastResult = "未找到通过签名校验的同目录更新包"
	a.releaseLoading = true
	page := func() onboardPage { return a.onboardPageFor(nil, Palette{}, a.onboardSnapshot()) }
	if p := page(); !p.primaryOK || p.primary != "沿用已装版本" || !strings.Contains(p.desc, dev.AppVer) {
		t.Fatal("no explicit choice to keep current version", p.primary, p.desc)
	}
	a.apkBusy = true
	if page().primaryOK {
		t.Fatal("advanced during verification")
	}
	a.apkBusy = false
	a.devices[0].Installed = false
	if page().primaryOK {
		t.Fatal("advanced without an installation")
	}
	a.devices[0].Installed = true
	a.devices[0].AppCode = 0
	if page().primaryOK {
		t.Fatal("advanced with an unknown version")
	}
	a.devices[0] = dev
	a.onboard.manualAPK = true
	if page().primaryOK {
		t.Fatal("bypassed an explicit reinstall")
	}
	a.onboard.manualAPK = false
	screen := ui.NewTester(a.View(), 820, 540)
	if !screen.HasText(a.apkLastResult) || screen.HasText("在线下载") {
		t.Fatal("lost verification warning or offered Quest download", screen.Texts())
	}
	click(t, screen, "沿用已装版本")
	if a.onboard.step != obLibrary || a.apkBusy || a.apkProgress != 0 {
		t.Fatal("reuse must advance without claiming an installation")
	}
}

func TestHeadsetPageSwitchesLocalAPKAndKeepsDesktopUpdates(t *testing.T) {
	a := newPairingTestApp(t)
	a.tab = TabSync
	a.devices = []adb.Device{swanDevice(), {Model: "Quest 3", Serial: "quest", State: "device"}}
	a.settings.TargetDeviceSerial = "swan"
	a.desktopVersionCode = 1
	a.releaseInfo = &apk.ReleaseInfo{TagName: "Quest-release", APKAsset: &apk.ReleaseAsset{VersionCode: 12},
		DesktopAsset: &apk.ReleaseAsset{Version: "2", VersionCode: 2}, HTMLURL: "https://example.invalid/"}
	a.localAPKs.Pico = []apk.LocalAPK{{Name: "ABPlayer-PICO.apk", Adjacent: true}}
	a.localAPKs.Quest = []apk.LocalAPK{{Name: "ABPlayer-Release.apk", Adjacent: true}}
	screen := ui.NewTester(a.View(), 960, 650)
	if !screen.HasText("PICO Space Pro") || !screen.HasText("ABPlayer-PICO.apk") || !screen.HasText("选包安装") ||
		screen.HasText("GH 更新") || screen.HasText("Quest-release") || !screen.HasText("前往 GitHub") ||
		!strings.Contains(a.TraySnapshot().QuestLine, "PICO Space Pro") {
		t.Fatal(screen.Texts())
	}
	old := a.primaryDeviceLocked()
	a.settings.TargetDeviceSerial = "quest"
	a.installLocalAPK("from-dialog.apk", old, true)
	if a.apkBusy || a.settings.LastLocalAPK != "" || !strings.Contains(a.notice, "已变化") {
		t.Fatal("dialog result redirected to new target")
	}
	screen.Frame()
	if !screen.HasText("GH 更新") || !screen.HasText("ABPlayer-Release.apk") || screen.HasText("ABPlayer-PICO.apk") {
		t.Fatal(screen.Texts())
	}
}

func TestSpaceProPairingReceipt(t *testing.T) {
	a := newPairingTestApp(t)
	a.devices = []adb.Device{swanDevice()}
	a.settings.TargetDeviceSerial = "swan"
	a.settings.PushAvm, a.settings.PushSpatial, a.settings.PushBilibili = true, false, false
	recordGuideSync(t, a, false)
	a.devices = nil
	a.invalidateChangedPairingLocked()
	if !a.pushDone || !a.wirelessReadyLocked() || a.pairedModelLocked() != "PICO Space Pro" {
		t.Fatal("unplug lost PICO receipt")
	}
	a.Shutdown()
	b := NewApp()
	t.Cleanup(b.Shutdown)
	b.lanAddrs = a.lanAddrs
	if b.persistedPairingValidLocked() == nil || !b.headsetAPKLocked(nil).pico || !b.wirelessReadyLocked() {
		t.Fatal("restart lost receipt or offered Quest updates")
	}
	b.devices = []adb.Device{swanDevice(), {Serial: "other", State: "device", Model: "Quest 3"}}
	if b.persistedPairingValidLocked() == nil {
		t.Fatal("second USB device discarded the still-selected PICO receipt")
	}
	b.devices = []adb.Device{{Serial: "swan", State: "device", Model: "Quest 3"}}
	if b.persistedPairingValidLocked() != nil || b.pairedModelLocked() == "PICO Space Pro" {
		t.Fatal("same serial reused a receipt across platforms")
	}
}
