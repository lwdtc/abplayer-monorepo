package uiapp

import (
	"fmt"
	"time"

	"github.com/egoist/mygo/ui"

	"ab-player-desktop/internal/adb"
	"ab-player-desktop/internal/apk"
	"ab-player-desktop/internal/config"
)

const headsetSuccessDuration = 5 * time.Second

// Only the feedback expires. Onboarding still needs the completed install,
// and the login relay can remain in use after the browser opens.
func headsetFeedbackVisible(c *ui.Context, until time.Time) bool {
	if until.IsZero() {
		return true
	}
	left := until.Sub(c.Now())
	if left <= 0 {
		return false
	}
	c.After(left)
	return true
}

func (a *App) pluginStatusLocked(c *ui.Context) string {
	if a.extPluginOK && !a.extPluginBusy && !headsetFeedbackVisible(c, a.extPluginUntil) {
		return ""
	}
	return a.extPluginStatus
}

// Never conflate a failed or skipped package query with an uninstalled APK.
func (a *App) headsetStatusLocked() string {
	dev := a.primaryDeviceLocked()
	if dev != nil {
		if dev.Installed {
			return fmt.Sprintf("已安装 %s (%d)", dev.AppVer, dev.AppCode)
		}
		if dev.PackageChecked {
			return "未安装"
		}
		return "未检测"
	}
	hasOtherOnline := false
	for _, d := range a.devices {
		if d.IsWireless() {
			continue
		}
		if serial := a.settings.TargetDeviceSerial; serial != "" && d.Serial != serial {
			if d.OnlineHeadset() {
				hasOtherOnline = true
			}
			continue
		}
		if d.State == "unauthorized" {
			return "未授权"
		}
		if d.OnlineHeadset() {
			return "未检测 · 请选择头显"
		}
	}
	if hasOtherOnline {
		return "未检测 · 请选择头显"
	}
	if !a.adbEnumerated {
		return "未检测"
	}
	return "未连接"
}

// A receipt only influences presentation after unplug. Installing or pairing
// always requires a fresh USB device.
func (a *App) picoSelectedLocked(dev *adb.Device) bool {
	if dev != nil {
		return dev.IsPico()
	}
	return (adb.Device{Model: a.pairedModelLocked()}).IsPico()
}

type headsetAPKView struct {
	pico          bool
	rel           *apk.ReleaseInfo
	relLoading    bool
	relErr        string
	localAPK      *apk.LocalAPK
	localHint     string
	installedFrom *apk.LocalAPK
	apkProgress   float64
	apkResult     string
}

// Never expose the Quest download to the PICO installer or onboarding flow.
func (a *App) headsetAPKLocked(dev *adb.Device) headsetAPKView {
	v := headsetAPKView{pico: a.picoSelectedLocked(dev)}
	if !v.pico {
		v.rel, v.relLoading, v.relErr = a.releaseInfo, a.releaseLoading, a.releaseErr
	}
	if matches := a.localAPKs.For(v.pico); len(matches) > 0 {
		v.localAPK = &matches[0]
	}
	if v.localAPK == nil || !v.localAPK.Adjacent {
		platform := "Quest"
		if v.pico {
			platform = "PICO"
		}
		switch {
		case a.localAPKs.HasPlugin:
			v.localHint = "已跳过媒体源插件，同目录缺少 " + platform + " 主程序。插件请用「头显」里的「装插件包」。"
		case len(a.localAPKs.For(!v.pico)) > 0 && a.localAPKs.For(!v.pico)[0].Adjacent:
			v.localHint = "已跳过另一平台的安装包，同目录缺少 " + platform + " 主程序。"
		}
	}
	if a.apkBusy || a.apkTargetSerial == "" || (dev != nil && dev.Serial == a.apkTargetSerial && v.pico == a.apkTargetPico) {
		v.apkProgress, v.apkResult = a.apkProgress, a.apkLastResult
		v.installedFrom = a.apkLocalSource
	}
	return v
}

func picoUpdateMessage(dev *adb.Device, rel *apk.ReleaseInfo) string {
	if dev == nil || !dev.IsPico() || !dev.Installed || dev.AppCode <= 0 ||
		rel == nil || rel.PicoAsset == nil || rel.PicoAsset.VersionCode <= dev.AppCode {
		return ""
	}
	return fmt.Sprintf("PICO 有更新（%s），请前往 GitHub 手动下载 ABPlayer-PICO.apk", rel.PicoAsset.Version)
}

func (a *App) renderApkSection(c *ui.Context, pal Palette) {
	a.mu.Lock()
	repo := config.ReleaseRepo(a.settings.GitHubRepo)
	dev := a.primaryDeviceLocked()
	v := a.headsetAPKLocked(dev)
	rel, relLoading, relErr, locAPK := v.rel, v.relLoading, v.relErr, v.localAPK
	busy := a.apkBusy
	pluginBusy := a.extPluginBusy
	pluginOK := a.extPluginOK
	pluginStatus := a.pluginStatusLocked(c)
	staging := a.settings.Staging()
	canCancel := a.apkCancel != nil
	pairing := a.pushBusy || a.scenes.busy
	stage := a.apkStage
	prog := v.apkProgress
	showProgress := busy || (prog > 0 && (prog < 1 || headsetFeedbackVisible(c, a.apkProgressUntil)))
	speed := a.apkSpeed
	lastRes := v.apkResult
	wirelessReady := a.wirelessReadyLocked()
	localVer := a.headsetStatusLocked()
	desktopUpdate := a.desktopUpdateAvailableLocked()
	picoMessage := picoUpdateMessage(dev, a.releaseInfo)
	desktopMessage, releaseURL := "", ""
	if desktopUpdate {
		desktopMessage = fmt.Sprintf("桌面端有新版（%s），请前往 GitHub 下载新 EXE 覆盖安装", a.releaseInfo.DesktopAsset.Version)
	}
	if a.releaseInfo != nil {
		releaseURL = a.releaseInfo.HTMLURL
	}
	checking := a.releaseLoading
	a.mu.Unlock()

	questOn := dev != nil
	preferLocal := locAPK != nil && locAPK.Adjacent && dev != nil && (!dev.Installed || locAPK.VersionCode > dev.AppCode)
	remoteVer := "未检测"
	hasRemoteAPK := rel != nil && rel.APKAsset != nil
	if rel != nil && rel.TagName != "" {
		remoteVer = rel.TagName
		if dev != nil && dev.Installed && !rel.NewerThan(dev.AppCode) {
			remoteVer += " · 已是最新"
			hasRemoteAPK = false
		}
	}

	surfaceCard(c.Key("apk-compact-card"), pal, 12, 14, 18).FillWidth().Gap(10).Children(func() {
		ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(14).Children(func() {
			ui.Column(c).Grow(1).Gap(3).Children(func() {
				ui.Row(c).AlignItems(ui.Center).Gap(8).Children(func() {
					ui.Text(c, "安装头显应用").FontSize(14).FontWeight(600).TextColor(pal.TextPrimary)
					verCol := pal.TextMuted
					verWeight := 500
					verLabel := "头显 " + localVer
					if dev != nil && dev.Installed {
						verCol, verWeight = pal.StatusOK, 600
					} else if wirelessReady {
						verLabel = "无线模式（插线可安装/更新）"
					}
					ui.Text(c, verLabel).FontSize(12).FontWeight(verWeight).TextColor(verCol).SingleLine()
					if v.pico {
						ui.Text(c, "· PICO 本地包").FontSize(11.5).TextColor(pal.TextMuted).SingleLine()
					} else if relLoading {
						ui.Text(c, "· 正在连通 GitHub…").FontSize(11.5).FontWeight(500).TextColor(pal.Accent).SingleLine()
					} else {
						ui.Text(c, "· GH "+remoteVer).FontSize(11.5).TextColor(pal.TextMuted).SingleLine()
					}
				})
				sub := repo
				subCol := pal.TextSecondary
				if busy {
					sub = stage
					if speed != "" {
						sub += " · " + speed
					}
				} else if pluginBusy {
					sub = pluginStatus
					if sub == "" {
						sub = "正在安装插件 APK…"
					}
				} else if relLoading {
					sub = "正在连通 GitHub 检查桌面端与头显最新版本…"
					subCol = pal.Accent
				} else if lastRes != "" {
					sub = lastRes
					if prog < 1 {
						subCol = pal.StatusWarn
					}
				} else if locAPK != nil {
					sub = fmt.Sprintf("本地 %s · %s (%s)", locAPK.Version, locAPK.Name, humanBytes(locAPK.Size))
				} else if v.localHint != "" {
					sub = v.localHint
				} else if relErr != "" {
					sub = relErr
					subCol = pal.StatusWarn
				} else if v.pico {
					sub = "请选择 PICO 主程序，或将 APK 放在桌面端同一目录"
				}
				ui.Text(c, sub).FontSize(12).TextColor(subCol).SingleLine().Tooltip(sub)
			})

			ui.Row(c).Gap(6).AlignItems(ui.Center).Children(func() {
				if busy && canCancel {
					if pillButton(c, "apk-gh-cancel", pal, iconStop, "取消下载", false, false) {
						a.CancelAPKDownload()
					}
				} else if !v.pico && pillButton(c, "apk-gh-install", pal, iconCloud, "GH 更新", hasRemoteAPK && !preferLocal, busy || pluginBusy || pairing || !hasRemoteAPK || !questOn) {
					a.DownloadAndInstallReleaseAPK()
				}
				if locAPK != nil {
					if pillButton(c, "apk-install-local", pal, iconApk, "本地直装", preferLocal, busy || pluginBusy || pairing || !questOn) {
						a.installLocalAPK(locAPK.Path, dev, false)
					}
				}
				if pillButton(c, "apk-pick-local", pal, iconFolder, "选包安装", false, busy || pluginBusy || pairing || !questOn) {
					a.PickLocalAPKAndInstall()
				}
				if !staging {
					if pillButton(c, "apk-install-provider", pal, iconPlus, "装插件包", false, busy || pluginBusy || pairing || !questOn) {
						a.PickProviderAPKAndInstall()
					}
				}
				checkTip := "检查桌面端与头显更新"
				if checking {
					checkTip = "正在连通 GitHub 检查更新…"
				}
				if spinIconGhostButton(c, "apk-check", pal, iconRefresh, checkTip, pal.Accent, checking, checking) {
					a.CheckAPKReleaseManual()
				}
				if rel != nil && rel.HTMLURL != "" {
					if iconGhostButton(c, "apk-open-gh", pal, iconExternal, "打开 GitHub Release", pal.Accent, false) {
						a.openExternal(rel.HTMLURL)
					}
				}
			})
		})

		if !pluginBusy && pluginStatus != "" {
			pCol := pal.TextMuted
			if pluginOK {
				pCol = pal.StatusOK
			} else {
				pCol = pal.StatusWarn
			}
			ui.Text(c, pluginStatus).FillWidth().FontSize(11.5).TextColor(pCol).SingleLine().Tooltip(pluginStatus)
		}

		if desktopUpdate || picoMessage != "" {
			ui.Row(c.Key("desktop-update-row")).FillWidth().AlignItems(ui.Center).Gap(10).Children(func() {
				ui.Column(c).Grow(1).Gap(4).Children(func() {
					for _, msg := range []string{picoMessage, desktopMessage} {
						if msg != "" {
							ui.Text(c, msg).FillWidth().FontSize(12).TextColor(pal.StatusWarn).SingleLine().Tooltip(msg)
						}
					}
				})
				if releaseURL != "" {
					if pillButton(c, "desktop-open-gh", pal, iconExternal, "前往 GitHub", true, false) {
						a.openExternal(releaseURL)
					}
				}
			})
		}

		if showProgress {
			ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(12).Children(func() {
				ui.Column(c).Grow(1).Children(func() {
					drawDualLinearBar(c, "apk-prog-bar", pal, 0, float32(prog), busy, 6, pal.Accent)
				})
				ui.Text(c, fmt.Sprintf("%.0f%%", clamp01(float32(prog))*100)).FontSize(12).FontWeight(600).TextColor(pal.Accent).SingleLine()
			})
		}
	})
}
