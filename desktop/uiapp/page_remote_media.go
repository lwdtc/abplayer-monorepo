package uiapp

import (
	"context"
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"strings"
	"time"

	"github.com/egoist/mygo/ui"

	"ab-player-desktop/internal/config"
	"ab-player-desktop/internal/syncpush"
)

type remoteMediaDraft struct {
	// Cloud drive add form
	cloudKind     string
	cloudAuth     string
	cloudName     string
	cloudURL      string
	cloudRoot     string
	cloudUser     string
	cloudClientID string
	cloudSecret   string
	cloudBusy     bool
	cloudOK       bool
	cloudStatus   string

	// Emby add form
	embyAuth   string
	embyName   string
	embyURL    string
	embyUser   string
	embySecret string
	embyBusy   bool
	embyOK     bool
	embyStatus string
}

func (a *App) cloudSyncStatusLocked() syncItemStatus {
	if a.settings.Staging() {
		return syncItemStatus{badge: "已隔离", detail: "Tier 4A 隔离验收模式下禁用网盘同步"}
	}
	if a.cloudVaultErr != "" {
		return syncItemStatus{badge: "凭据异常", detail: a.cloudVaultErr, warn: true}
	}
	n := len(a.settings.CloudDrives)
	state := "侧栏：开"
	if !a.settings.CloudDriveEnabled {
		state = "侧栏：关"
	}
	if n == 0 {
		return syncItemStatus{ready: true, badge: state, detail: "仅同步侧栏开关（可在「设置 → 网盘与 Emby」添加连接）"}
	}
	return syncItemStatus{ready: true, badge: fmt.Sprintf("%d 项 · %s", n, state), detail: "按 ID 增量合并，不删除头显本地连接与 115 登录态"}
}

func (a *App) embySyncStatusLocked() syncItemStatus {
	if a.settings.Staging() {
		return syncItemStatus{badge: "已隔离", detail: "Tier 4A 隔离验收模式下禁用 Emby 同步"}
	}
	if a.embyVaultErr != "" {
		return syncItemStatus{badge: "凭据异常", detail: a.embyVaultErr, warn: true}
	}
	n := len(a.settings.EmbyServers)
	state := "侧栏：开"
	if !a.settings.EmbyEnabled {
		state = "侧栏：关"
	}
	if n == 0 {
		return syncItemStatus{ready: true, badge: state, detail: "仅同步侧栏开关（可在「设置 → 网盘与 Emby」添加服务器）"}
	}
	return syncItemStatus{ready: true, badge: fmt.Sprintf("%d 台 · %s", n, state), detail: "按 ID 增量合并，不删除头显本地服务器"}
}

func (a *App) buildCloudPayloadsLocked() []syncpush.CloudDrivePayload {
	if a.settings.Staging() || len(a.settings.CloudDrives) == 0 {
		return nil
	}
	out := make([]syncpush.CloudDrivePayload, 0, len(a.settings.CloudDrives))
	for _, d := range a.settings.CloudDrives {
		p := syncpush.CloudDrivePayload{
			ID:       d.ID,
			Kind:     d.Kind,
			Name:     d.Name,
			BaseURL:  d.BaseURL,
			Username: d.Username,
			ClientID: d.ClientID,
			AuthMode: d.AuthMode,
			RootPath: d.RootPath,
		}
		if d.Kind != "115_open" && d.AuthMode != "none" {
			p.Secret = syncpush.ScopedSecret(a.cloudSecrets, d.ID, d.Kind, d.BaseURL, d.AuthMode)
		}
		out = append(out, p)
	}
	return out
}

func (a *App) buildEmbyPayloadsLocked() []syncpush.EmbyServerPayload {
	if a.settings.Staging() || len(a.settings.EmbyServers) == 0 {
		return nil
	}
	out := make([]syncpush.EmbyServerPayload, 0, len(a.settings.EmbyServers))
	for _, s := range a.settings.EmbyServers {
		p := syncpush.EmbyServerPayload{
			ID:       s.ID,
			Kind:     s.Kind,
			Name:     s.Name,
			BaseURL:  s.BaseURL,
			AuthMode: s.AuthMode,
			Username: s.Username,
			UserID:   s.UserID,
			Secret:   syncpush.ScopedSecret(a.embySecrets, s.ID, s.Kind, s.BaseURL, s.AuthMode),
		}
		out = append(out, p)
	}
	return out
}

func fingerprintJSON(v any) [sha256.Size]byte {
	b, _ := json.Marshal(v)
	return sha256.Sum256(b)
}

func (a *App) ensureRemoteDraftDefaultsLocked() {
	if a.remoteDraft.cloudKind == "" {
		a.remoteDraft.cloudKind = "webdav"
	}
	if !syncpush.IsAllowedCloudAuth(a.remoteDraft.cloudKind, a.remoteDraft.cloudAuth) {
		switch a.remoteDraft.cloudKind {
		case "webdav":
			a.remoteDraft.cloudAuth = "basic"
		case "openlist":
			a.remoteDraft.cloudAuth = "password"
		case "115_open":
			a.remoteDraft.cloudAuth = "pkce"
		}
	}
	if a.remoteDraft.cloudRoot == "" && a.remoteDraft.cloudKind != "115_open" {
		a.remoteDraft.cloudRoot = "/"
	}
	if a.remoteDraft.embyAuth != "password" && a.remoteDraft.embyAuth != "api_key" {
		a.remoteDraft.embyAuth = "password"
	}
}

func (a *App) addCloudDriveFromDraft(probeFirst bool) {
	a.mu.Lock()
	a.ensureRemoteDraftDefaultsLocked()
	if a.remoteDraft.cloudBusy || a.settings.Staging() {
		a.mu.Unlock()
		return
	}
	if len(a.settings.CloudDrives) >= syncpush.MaxRemoteEntriesPerKind {
		a.remoteDraft.cloudOK = false
		a.remoteDraft.cloudStatus = fmt.Sprintf("最多保存 %d 个网盘连接", syncpush.MaxRemoteEntriesPerKind)
		a.mu.Unlock()
		a.invalidate()
		return
	}
	draft := syncpush.CloudDrivePayload{
		ID:       config.NewUUID(),
		Kind:     a.remoteDraft.cloudKind,
		Name:     a.remoteDraft.cloudName,
		BaseURL:  a.remoteDraft.cloudURL,
		Username: a.remoteDraft.cloudUser,
		ClientID: a.remoteDraft.cloudClientID,
		AuthMode: a.remoteDraft.cloudAuth,
		Secret:   a.remoteDraft.cloudSecret,
		RootPath: a.remoteDraft.cloudRoot,
	}
	clean, err := syncpush.ValidateCloudDrivePayload(draft)
	if err != nil {
		a.remoteDraft.cloudOK = false
		a.remoteDraft.cloudStatus = err.Error()
		a.mu.Unlock()
		a.invalidate()
		return
	}
	a.remoteDraft.cloudBusy = true
	a.remoteDraft.cloudStatus = "正在保存…"
	if probeFirst {
		a.remoteDraft.cloudStatus = "正在测试连接…"
	}
	a.mu.Unlock()
	a.invalidate()

	go func() {
		probeMsg := "已保存网盘连接"
		if probeFirst {
			ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
			msg, perr := syncpush.ProbeCloudDrive(ctx, clean)
			cancel()
			if perr != nil {
				a.mu.Lock()
				a.remoteDraft.cloudBusy = false
				a.remoteDraft.cloudOK = false
				a.remoteDraft.cloudStatus = perr.Error()
				a.mu.Unlock()
				a.invalidate()
				return
			}
			probeMsg = msg
		}
		var newMap syncpush.RemoteSecretMap
		var serr error
		if clean.Kind != "115_open" && clean.AuthMode != "none" && clean.Secret != "" {
			newMap, serr = syncpush.SaveCloudDriveSecret(clean.ID, clean.Kind, clean.BaseURL, clean.AuthMode, clean.Secret)
		}
		a.mu.Lock()
		a.remoteDraft.cloudBusy = false
		if serr != nil {
			a.remoteDraft.cloudOK = false
			a.remoteDraft.cloudStatus = serr.Error()
			a.mu.Unlock()
			a.invalidate()
			return
		}
		if newMap != nil {
			a.cloudSecrets = newMap
		}
		a.settings.CloudDrives = append(a.settings.CloudDrives, config.CloudDriveConfig{
			ID:       clean.ID,
			Kind:     clean.Kind,
			Name:     clean.Name,
			BaseURL:  clean.BaseURL,
			Username: clean.Username,
			ClientID: clean.ClientID,
			AuthMode: clean.AuthMode,
			RootPath: clean.RootPath,
		})
		a.settings.PushCloudDrives = true
		a.remoteDraft.cloudName = ""
		a.remoteDraft.cloudURL = ""
		a.remoteDraft.cloudUser = ""
		a.remoteDraft.cloudClientID = ""
		a.remoteDraft.cloudSecret = ""
		a.remoteDraft.cloudRoot = "/"
		a.remoteDraft.cloudOK = true
		a.remoteDraft.cloudStatus = probeMsg
		a.saveAsyncLocked()
		a.mu.Unlock()
		a.invalidate()
	}()
}

func (a *App) removeCloudDrive(id string) {
	a.mu.Lock()
	if a.settings.Staging() {
		a.mu.Unlock()
		return
	}
	a.mu.Unlock()
	newMap, err := syncpush.DeleteCloudDriveSecret(id)
	a.mu.Lock()
	defer a.mu.Unlock()
	if err != nil {
		a.remoteDraft.cloudOK = false
		a.remoteDraft.cloudStatus = err.Error()
		return
	}
	a.cloudSecrets = newMap
	kept := a.settings.CloudDrives[:0]
	for _, d := range a.settings.CloudDrives {
		if d.ID != id {
			kept = append(kept, d)
		}
	}
	a.settings.CloudDrives = kept
	a.remoteDraft.cloudOK = true
	a.remoteDraft.cloudStatus = "已移除本地配置（不影响网盘文件与头显既有条目）"
	a.saveAsyncLocked()
}

func (a *App) addEmbyServerFromDraft() {
	a.mu.Lock()
	a.ensureRemoteDraftDefaultsLocked()
	if a.remoteDraft.embyBusy || a.settings.Staging() {
		a.mu.Unlock()
		return
	}
	if len(a.settings.EmbyServers) >= syncpush.MaxRemoteEntriesPerKind {
		a.remoteDraft.embyOK = false
		a.remoteDraft.embyStatus = fmt.Sprintf("最多保存 %d 台 Emby 服务器", syncpush.MaxRemoteEntriesPerKind)
		a.mu.Unlock()
		a.invalidate()
		return
	}
	draft := syncpush.EmbyServerPayload{
		ID:       config.NewUUID(),
		Kind:     "emby",
		Name:     a.remoteDraft.embyName,
		BaseURL:  a.remoteDraft.embyURL,
		AuthMode: a.remoteDraft.embyAuth,
		Username: a.remoteDraft.embyUser,
		Secret:   a.remoteDraft.embySecret,
	}
	deviceID := a.settings.DesktopID
	clean, err := syncpush.ValidateEmbyServerPayload(draft)
	if err != nil {
		a.remoteDraft.embyOK = false
		a.remoteDraft.embyStatus = err.Error()
		a.mu.Unlock()
		a.invalidate()
		return
	}
	a.remoteDraft.embyBusy = true
	a.remoteDraft.embyStatus = "正在验证并换取访问令牌…"
	a.mu.Unlock()
	a.invalidate()

	go func() {
		ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
		ex, perr := syncpush.AuthenticateAndProbeEmby(ctx, clean, deviceID)
		cancel()
		if perr != nil {
			a.mu.Lock()
			a.remoteDraft.embyBusy = false
			a.remoteDraft.embyOK = false
			a.remoteDraft.embyStatus = perr.Error()
			a.mu.Unlock()
			a.invalidate()
			return
		}
		// Never persist raw plaintext password; store exchanged token/API key only.
		newMap, serr := syncpush.SaveEmbyServerSecret(clean.ID, ex.Kind, clean.BaseURL, ex.AuthMode, ex.Secret)
		a.mu.Lock()
		a.remoteDraft.embyBusy = false
		if serr != nil {
			a.remoteDraft.embyOK = false
			a.remoteDraft.embyStatus = serr.Error()
			a.mu.Unlock()
			a.invalidate()
			return
		}
		a.embySecrets = newMap
		name := clean.Name
		if strings.TrimSpace(draft.Name) == "" && ex.ServerName != "" {
			name = ex.ServerName
		}
		a.settings.EmbyServers = append(a.settings.EmbyServers, config.EmbyServerConfig{
			ID:       clean.ID,
			Kind:     ex.Kind,
			Name:     name,
			BaseURL:  clean.BaseURL,
			AuthMode: ex.AuthMode,
			Username: clean.Username,
			UserID:   ex.UserID,
		})
		a.settings.PushEmbyServers = true
		a.remoteDraft.embyName = ""
		a.remoteDraft.embyURL = ""
		a.remoteDraft.embyUser = ""
		a.remoteDraft.embySecret = ""
		a.remoteDraft.embyOK = true
		a.remoteDraft.embyStatus = fmt.Sprintf("已验证并保存：%s（%s）", name, ex.Kind)
		a.saveAsyncLocked()
		a.mu.Unlock()
		a.invalidate()
	}()
}

func (a *App) removeEmbyServer(id string) {
	a.mu.Lock()
	if a.settings.Staging() {
		a.mu.Unlock()
		return
	}
	a.mu.Unlock()
	newMap, err := syncpush.DeleteEmbyServerSecret(id)
	a.mu.Lock()
	defer a.mu.Unlock()
	if err != nil {
		a.remoteDraft.embyOK = false
		a.remoteDraft.embyStatus = err.Error()
		return
	}
	a.embySecrets = newMap
	kept := a.settings.EmbyServers[:0]
	for _, s := range a.settings.EmbyServers {
		if s.ID != id {
			kept = append(kept, s)
		}
	}
	a.settings.EmbyServers = kept
	a.remoteDraft.embyOK = true
	a.remoteDraft.embyStatus = "已移除本地服务器配置"
	a.saveAsyncLocked()
}

func (a *App) renderRemoteMediaSettings(c *ui.Context, pal Palette, cfg config.Settings) {
	a.mu.Lock()
	a.ensureRemoteDraftDefaultsLocked()
	rd := a.remoteDraft
	questOn := a.primaryDeviceLocked() != nil
	pushBusy := a.pushBusy
	apkBusy := a.apkBusy
	cloudErr := a.cloudVaultErr
	embyErr := a.embyVaultErr
	a.mu.Unlock()

	disabled := cfg.Staging()
	ui.Box(c).FillWidth().Height(1).Background(pal.Divider)
	ui.Column(c.Key("set-remote-media")).FillWidth().Gap(10).Children(func() {
		ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(8).Children(func() {
			ui.Text(c, "网盘与 Emby（头显直连）").FontSize(12.5).FontWeight(600).TextColor(pal.TextPrimary)
			ui.Text(c, "支持头显独立直连，也可在此填写后同步").FontSize(11).TextColor(pal.TextMuted)
			ui.Spacer(c)
		})

		ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(18).Children(func() {
			ui.Row(c).AlignItems(ui.Center).Gap(8).Children(func() {
				ce := cfg.CloudDriveEnabled
				if ui.Switch(c.Key("sw-cloud-enabled"), &ce).Label("头显显示网盘侧栏").Disabled(disabled).Changed() {
					a.mu.Lock()
					a.settings.CloudDriveEnabled = ce
					a.mu.Unlock()
					a.saveSettings()
				}
				ui.Text(c, "显示头显「网盘」侧栏").FontSize(12).TextColor(pal.TextPrimary)
			})
			ui.Row(c).AlignItems(ui.Center).Gap(8).Children(func() {
				ee := cfg.EmbyEnabled
				if ui.Switch(c.Key("sw-emby-enabled"), &ee).Label("头显显示 Emby 侧栏").Disabled(disabled).Changed() {
					a.mu.Lock()
					a.settings.EmbyEnabled = ee
					a.mu.Unlock()
					a.saveSettings()
				}
				ui.Text(c, "显示头显「Emby」侧栏").FontSize(12).TextColor(pal.TextPrimary)
			})
			ui.Spacer(c)
		})

		// Cloud drives section
		ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(8).Children(func() {
			ui.Text(c, fmt.Sprintf("网盘连接（%d/%d）", len(cfg.CloudDrives), syncpush.MaxRemoteEntriesPerKind)).FontSize(12).FontWeight(600).TextColor(pal.TextPrimary)
			ui.Spacer(c)
			pc := cfg.PushCloudDrives
			if ui.Switch(c.Key("sw-push-cloud"), &pc).Label("随配对同步").Disabled(disabled).Changed() {
				a.mu.Lock()
				a.settings.PushCloudDrives = pc
				a.mu.Unlock()
				a.saveSettings()
			}
			ui.Text(c, "随配对同步").FontSize(11.5).TextColor(pal.TextMuted)
			if pillButton(c, "cloud-sync-now", pal, iconSync, "仅同步网盘", false, disabled || !questOn || pushBusy || apkBusy) {
				a.mu.Lock()
				a.settingsOpen = false
				a.mu.Unlock()
				a.beginPairing("cloud_drive")
			}
		})
		if cloudErr != "" {
			ui.Text(c, "凭据库读取异常（已锁定写入）："+cloudErr).FontSize(11).TextColor(pal.StatusErr)
		}
		for _, d := range cfg.CloudDrives {
			item := d
			ui.Row(c.Key("cd-row-"+item.ID)).FillWidth().AlignItems(ui.Center).Gap(8).Children(func() {
				info := fmt.Sprintf("%s  ·  %s  ·  %s", item.Name, item.Kind, item.BaseURL)
				ui.Text(c, info).Grow(1).FontSize(11.5).TextColor(pal.TextSecondary).SingleLine()
				if pillButton(c, "cd-del-"+item.ID, pal, nil, "删除", false, disabled) {
					go func() {
						a.removeCloudDrive(item.ID)
						a.invalidate()
					}()
				}
			})
		}
		if !disabled {
			ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(6).Children(func() {
				ui.Text(c, "协议").Width(64).FontSize(11.5).TextColor(pal.TextMuted)
				for _, opt := range []struct{ id, lbl string }{{"webdav", "WebDAV"}, {"openlist", "OpenList"}, {"115_open", "115 官方"}} {
					if pillButton(c, "cd-k-"+opt.id, pal, nil, opt.lbl, rd.cloudKind == opt.id, rd.cloudBusy) {
						a.mu.Lock()
						a.remoteDraft.cloudKind = opt.id
						a.ensureRemoteDraftDefaultsLocked()
						a.remoteDraft.cloudStatus = ""
						a.mu.Unlock()
					}
				}
			})
			ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(6).Children(func() {
				ui.Text(c, "名称").Width(44).FontSize(11.5).TextColor(pal.TextMuted)
				name := rd.cloudName
				if ui.TextInput(c.Key("cd-name"), &name).Grow(1).Placeholder("如：家庭 NAS").Changed() {
					a.mu.Lock()
					a.remoteDraft.cloudName = name
					a.mu.Unlock()
				}
				if rd.cloudKind == "115_open" {
					ui.Text(c, "ClientID").Width(58).FontSize(11.5).TextColor(pal.TextMuted)
					cid := rd.cloudClientID
					if ui.TextInput(c.Key("cd-cid"), &cid).Grow(2).Placeholder("选填；115 需在头显扫码登录").Changed() {
						a.mu.Lock()
						a.remoteDraft.cloudClientID = cid
						a.mu.Unlock()
					}
				} else {
					ui.Text(c, "地址").Width(38).FontSize(11.5).TextColor(pal.TextMuted)
					u := rd.cloudURL
					if ui.TextInput(c.Key("cd-url"), &u).Grow(2).Placeholder("http(s)://主机:端口/路径").Changed() {
						a.mu.Lock()
						a.remoteDraft.cloudURL = u
						a.mu.Unlock()
					}
				}
			})
			if rd.cloudKind != "115_open" {
				ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(6).Children(func() {
					ui.Text(c, "认证").Width(44).FontSize(11.5).TextColor(pal.TextMuted)
					modes := []struct{ id, lbl string }{{"basic", "账密 (Basic)"}, {"none", "免密"}}
					if rd.cloudKind == "openlist" {
						modes = []struct{ id, lbl string }{{"password", "账密登录"}, {"token", "令牌"}, {"none", "免密"}}
					}
					for _, m := range modes {
						if pillButton(c, "cd-a-"+m.id, pal, nil, m.lbl, rd.cloudAuth == m.id, rd.cloudBusy) {
							a.mu.Lock()
							a.remoteDraft.cloudAuth = m.id
							a.mu.Unlock()
						}
					}
					ui.Text(c, "根目录").Width(46).FontSize(11.5).TextColor(pal.TextMuted)
					root := rd.cloudRoot
					if ui.TextInput(c.Key("cd-root"), &root).Width(88).Placeholder("/").Changed() {
						a.mu.Lock()
						a.remoteDraft.cloudRoot = root
						a.mu.Unlock()
					}
				})
				if rd.cloudAuth != "none" {
					ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(6).Children(func() {
						if rd.cloudAuth != "token" {
							ui.Text(c, "用户名").Width(44).FontSize(11.5).TextColor(pal.TextMuted)
							user := rd.cloudUser
							if ui.TextInput(c.Key("cd-user"), &user).Grow(1).Placeholder("输入用户名").Changed() {
								a.mu.Lock()
								a.remoteDraft.cloudUser = user
								a.mu.Unlock()
							}
						}
						secLbl := "密码"
						secPh := "输入密码"
						if rd.cloudAuth == "token" {
							secLbl = "令牌"
							secPh = "输入 OpenList Token"
						}
						ui.Text(c, secLbl).Width(44).FontSize(11.5).TextColor(pal.TextMuted)
						sec := rd.cloudSecret
						if ui.TextInput(c.Key("cd-sec"), &sec).Password().Grow(1).Placeholder(secPh).Changed() {
							a.mu.Lock()
							a.remoteDraft.cloudSecret = sec
							a.mu.Unlock()
						}
					})
				}
			}
			ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(8).Children(func() {
				if pillButton(c, "cd-add-probe", pal, iconRefresh, "测试并添加", true, rd.cloudBusy) {
					a.addCloudDriveFromDraft(true)
				}
				if pillButton(c, "cd-add-raw", pal, nil, "直接添加", false, rd.cloudBusy) {
					a.addCloudDriveFromDraft(false)
				}
				if rd.cloudStatus != "" {
					col := pal.StatusErr
					if rd.cloudOK {
						col = pal.StatusOK
					}
					ui.Text(c, rd.cloudStatus).Grow(1).FontSize(11).TextColor(col).SingleLine()
				}
			})
		}

		// Emby servers section
		ui.Box(c).FillWidth().Height(1).Background(pal.Divider)
		ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(8).Children(func() {
			ui.Text(c, fmt.Sprintf("Emby / Jellyfin 服务器（%d/%d）", len(cfg.EmbyServers), syncpush.MaxRemoteEntriesPerKind)).FontSize(12).FontWeight(600).TextColor(pal.TextPrimary)
			ui.Spacer(c)
			pe := cfg.PushEmbyServers
			if ui.Switch(c.Key("sw-push-emby"), &pe).Label("随配对同步").Disabled(disabled).Changed() {
				a.mu.Lock()
				a.settings.PushEmbyServers = pe
				a.mu.Unlock()
				a.saveSettings()
			}
			ui.Text(c, "随配对同步").FontSize(11.5).TextColor(pal.TextMuted)
			if pillButton(c, "emby-sync-now", pal, iconSync, "仅同步 Emby", false, disabled || !questOn || pushBusy || apkBusy) {
				a.mu.Lock()
				a.settingsOpen = false
				a.mu.Unlock()
				a.beginPairing("emby")
			}
		})
		if embyErr != "" {
			ui.Text(c, "凭据库读取异常（已锁定写入）："+embyErr).FontSize(11).TextColor(pal.StatusErr)
		}
		for _, s := range cfg.EmbyServers {
			item := s
			ui.Row(c.Key("em-row-"+item.ID)).FillWidth().AlignItems(ui.Center).Gap(8).Children(func() {
				info := fmt.Sprintf("%s  ·  %s  ·  %s（%s）", item.Name, item.Kind, item.BaseURL, item.AuthMode)
				ui.Text(c, info).Grow(1).FontSize(11.5).TextColor(pal.TextSecondary).SingleLine()
				if pillButton(c, "em-del-"+item.ID, pal, nil, "删除", false, disabled) {
					go func() {
						a.removeEmbyServer(item.ID)
						a.invalidate()
					}()
				}
			})
		}
		if !disabled {
			ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(6).Children(func() {
				ui.Text(c, "名称").Width(44).FontSize(11.5).TextColor(pal.TextMuted)
				name := rd.embyName
				if ui.TextInput(c.Key("em-name"), &name).Grow(1).Placeholder("留空自动读取").Changed() {
					a.mu.Lock()
					a.remoteDraft.embyName = name
					a.mu.Unlock()
				}
				ui.Text(c, "地址").Width(38).FontSize(11.5).TextColor(pal.TextMuted)
				u := rd.embyURL
				if ui.TextInput(c.Key("em-url"), &u).Grow(2).Placeholder("http(s)://主机:8096 或 /emby").Changed() {
					a.mu.Lock()
					a.remoteDraft.embyURL = u
					a.mu.Unlock()
				}
			})
			ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(6).Children(func() {
				ui.Text(c, "方式").Width(44).FontSize(11.5).TextColor(pal.TextMuted)
				if pillButton(c, "em-a-pwd", pal, nil, "密码登录", rd.embyAuth == "password", rd.embyBusy) {
					a.mu.Lock()
					a.remoteDraft.embyAuth = "password"
					a.mu.Unlock()
				}
				if pillButton(c, "em-a-key", pal, nil, "API Key", rd.embyAuth == "api_key", rd.embyBusy) {
					a.mu.Lock()
					a.remoteDraft.embyAuth = "api_key"
					a.mu.Unlock()
				}
				ui.Text(c, "用户名").Width(44).FontSize(11.5).TextColor(pal.TextMuted)
				user := rd.embyUser
				if ui.TextInput(c.Key("em-user"), &user).Grow(1).Placeholder("输入用户名").Changed() {
					a.mu.Lock()
					a.remoteDraft.embyUser = user
					a.mu.Unlock()
				}
				secLbl := "密码"
				ph := "仅用于换取令牌"
				if rd.embyAuth == "api_key" {
					secLbl = "Key"
					ph = "输入 API Key"
				}
				ui.Text(c, secLbl).Width(36).FontSize(11.5).TextColor(pal.TextMuted)
				sec := rd.embySecret
				if ui.TextInput(c.Key("em-sec"), &sec).Password().Grow(1).Placeholder(ph).Changed() {
					a.mu.Lock()
					a.remoteDraft.embySecret = sec
					a.mu.Unlock()
				}
			})
			ui.Row(c).FillWidth().AlignItems(ui.Center).Gap(8).Children(func() {
				if pillButton(c, "em-add", pal, iconRefresh, "验证并添加", true, rd.embyBusy) {
					a.addEmbyServerFromDraft()
				}
				if rd.embyStatus != "" {
					col := pal.StatusErr
					if rd.embyOK {
						col = pal.StatusOK
					}
					ui.Text(c, rd.embyStatus).Grow(1).FontSize(11).TextColor(col).SingleLine()
				}
			})
		}
	})
}
