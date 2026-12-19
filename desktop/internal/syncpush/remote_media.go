package syncpush

import (
	"bytes"
	"context"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"
	"unicode"
	"unicode/utf16"

	"ab-player-desktop/internal/config"
	"ab-player-desktop/internal/crypto"
)

const (
	MaxRemoteEntriesPerKind  = 16
	MaxPairingPayloadBytes   = 65536
	MaxRemoteIDLen           = 64
	MaxRemoteNameLen         = 64
	MaxRemoteURLLen          = 512
	MaxRemotePathLen         = 512
	MaxRemoteIdentityLen     = 128
	MaxRemoteSecretLen       = 4096
	remoteMediaUserAgent     = "ABPlayer/1.2 (Desktop)"
	open115DefaultAPIBaseURL = "https://proapi.115.com"
)

// CloudDrivePayload is a single cloud-drive entry serialized inside ConfigPayload.
type CloudDrivePayload struct {
	ID       string `json:"id"`
	Kind     string `json:"kind"`
	Name     string `json:"name"`
	BaseURL  string `json:"base_url"`
	Username string `json:"username,omitempty"`
	ClientID string `json:"client_id,omitempty"`
	AuthMode string `json:"auth_mode"`
	Secret   string `json:"secret,omitempty"`
	RootPath string `json:"root_path,omitempty"`
}

// EmbyServerPayload is a single Emby/Jellyfin entry serialized inside ConfigPayload.
type EmbyServerPayload struct {
	ID       string `json:"id"`
	Kind     string `json:"kind"`
	Name     string `json:"name"`
	BaseURL  string `json:"base_url"`
	AuthMode string `json:"auth_mode"`
	Username string `json:"username,omitempty"`
	UserID   string `json:"user_id,omitempty"`
	Secret   string `json:"secret,omitempty"`
}

// RemoteSecretEnvelope binds a persisted secret to its normalized kind, base_url, and auth_mode.
type RemoteSecretEnvelope struct {
	Kind      string    `json:"kind"`
	BaseURL   string    `json:"base_url"`
	AuthMode  string    `json:"auth_mode"`
	Secret    string    `json:"secret"`
	UpdatedAt time.Time `json:"updated_at"`
}

// RemoteSecretMap stores encrypted secrets keyed by entry ID.
type RemoteSecretMap map[string]RemoteSecretEnvelope

var (
	cloudVaultMu sync.Mutex
	embyVaultMu  sync.Mutex
)

func cloudVaultPath() string { return filepath.Join(config.ConfigDir(), "cloud_drives.dpapi") }
func embyVaultPath() string  { return filepath.Join(config.ConfigDir(), "emby_servers.dpapi") }

func loadSecretMap(mu *sync.Mutex, path string) (RemoteSecretMap, error) {
	mu.Lock()
	defer mu.Unlock()
	return loadSecretMapLocked(path)
}

func loadSecretMapLocked(path string) (RemoteSecretMap, error) {
	raw, err := os.ReadFile(path)
	if err != nil {
		if os.IsNotExist(err) {
			return RemoteSecretMap{}, nil
		}
		return nil, err
	}
	if len(raw) == 0 {
		return RemoteSecretMap{}, nil
	}
	plain, err := crypto.Unprotect(raw)
	if err != nil {
		return nil, err
	}
	var out RemoteSecretMap
	if err := json.Unmarshal(plain, &out); err != nil {
		return nil, err
	}
	if out == nil {
		out = RemoteSecretMap{}
	}
	return out, nil
}

func mutateSecretMap(mu *sync.Mutex, path string, fn func(m RemoteSecretMap)) (RemoteSecretMap, error) {
	mu.Lock()
	defer mu.Unlock()
	cur, err := loadSecretMapLocked(path)
	if err != nil {
		// Refuse to overwrite an existing unreadable vault file on non-ErrNotExist errors.
		return nil, fmt.Errorf("无法读取既有加密凭据库，已取消写入以防清空：%w", err)
	}
	fn(cur)
	if len(cur) == 0 {
		if rmErr := os.Remove(path); rmErr != nil && !os.IsNotExist(rmErr) {
			return nil, rmErr
		}
		return cur, nil
	}
	if err := os.MkdirAll(config.ConfigDir(), 0o700); err != nil {
		return nil, err
	}
	plain, err := json.Marshal(cur)
	if err != nil {
		return nil, err
	}
	enc, err := crypto.Protect(plain)
	if err != nil {
		return nil, err
	}
	tmpFile, err := os.CreateTemp(config.ConfigDir(), filepath.Base(path)+".*.tmp")
	if err != nil {
		return nil, err
	}
	tmpName := tmpFile.Name()
	if _, err := tmpFile.Write(enc); err != nil {
		_ = tmpFile.Close()
		_ = os.Remove(tmpName)
		return nil, err
	}
	if err := tmpFile.Close(); err != nil {
		_ = os.Remove(tmpName)
		return nil, err
	}
	if err := os.Rename(tmpName, path); err != nil {
		_ = os.Remove(tmpName)
		return nil, err
	}
	return cur, nil
}

func LoadCloudDriveSecrets() (RemoteSecretMap, error) {
	return loadSecretMap(&cloudVaultMu, cloudVaultPath())
}

func SaveCloudDriveSecret(id, kind, baseURL, authMode, secret string) (RemoteSecretMap, error) {
	return mutateSecretMap(&cloudVaultMu, cloudVaultPath(), func(m RemoteSecretMap) {
		if strings.TrimSpace(secret) == "" {
			delete(m, id)
			return
		}
		m[id] = RemoteSecretEnvelope{
			Kind:      strings.ToLower(strings.TrimSpace(kind)),
			BaseURL:   strings.TrimRight(strings.TrimSpace(baseURL), "/"),
			AuthMode:  strings.ToLower(strings.TrimSpace(authMode)),
			Secret:    secret,
			UpdatedAt: time.Now(),
		}
	})
}

func DeleteCloudDriveSecret(id string) (RemoteSecretMap, error) {
	return mutateSecretMap(&cloudVaultMu, cloudVaultPath(), func(m RemoteSecretMap) {
		delete(m, id)
	})
}

func LoadEmbyServerSecrets() (RemoteSecretMap, error) {
	return loadSecretMap(&embyVaultMu, embyVaultPath())
}

func SaveEmbyServerSecret(id, kind, baseURL, authMode, secret string) (RemoteSecretMap, error) {
	return mutateSecretMap(&embyVaultMu, embyVaultPath(), func(m RemoteSecretMap) {
		if strings.TrimSpace(secret) == "" {
			delete(m, id)
			return
		}
		m[id] = RemoteSecretEnvelope{
			Kind:      strings.ToLower(strings.TrimSpace(kind)),
			BaseURL:   strings.TrimRight(strings.TrimSpace(baseURL), "/"),
			AuthMode:  strings.ToLower(strings.TrimSpace(authMode)),
			Secret:    secret,
			UpdatedAt: time.Now(),
		}
	})
}

func DeleteEmbyServerSecret(id string) (RemoteSecretMap, error) {
	return mutateSecretMap(&embyVaultMu, embyVaultPath(), func(m RemoteSecretMap) {
		delete(m, id)
	})
}

func hasControlOrFormat(s string) bool {
	for _, r := range s {
		if unicode.IsControl(r) || unicode.Is(unicode.Cf, r) {
			return true
		}
	}
	return false
}

func validOptionalField(s string, maxLen int) bool {
	return len(s) <= maxLen && !hasControlOrFormat(s)
}

func validRequiredField(s string, maxLen int) bool {
	return strings.TrimSpace(s) != "" && len(s) <= maxLen && !hasControlOrFormat(s)
}

// ValidateRemoteBaseURL normalizes an http(s) URL allowing optional subpaths (e.g. /emby, /dav),
// rejecting userinfo, backslashes, traversal segments, query, fragment, and control chars.
func ValidateRemoteBaseURL(raw string) (string, bool) {
	s := strings.TrimSpace(raw)
	if s == "" || len(s) > MaxRemoteURLLen {
		return "", false
	}
	for _, r := range s {
		if unicode.IsSpace(r) || unicode.IsControl(r) || unicode.Is(unicode.Cf, r) || r == '@' || r == '\\' {
			return "", false
		}
	}
	if !strings.Contains(s, "://") {
		s = "http://" + s
	}
	u, err := url.Parse(s)
	if err != nil || (u.Scheme != "http" && u.Scheme != "https") || u.User != nil || u.Host == "" || u.Hostname() == "" {
		return "", false
	}
	if u.RawQuery != "" || u.Fragment != "" {
		return "", false
	}
	scheme := strings.ToLower(u.Scheme)
	host := strings.ToLower(u.Hostname())
	port := u.Port()
	if strings.Contains(host, ":") && !strings.HasPrefix(host, "[") {
		host = "[" + host + "]"
	}
	authority := host
	if port != "" && !((scheme == "http" && port == "80") || (scheme == "https" && port == "443")) {
		authority = host + ":" + port
	}
	rawPath := u.EscapedPath()
	parts := strings.Split(rawPath, "/")
	var kept []string
	for _, seg := range parts {
		if seg == "" {
			continue
		}
		dec, err := url.PathUnescape(seg)
		if err != nil || dec == "." || dec == ".." || strings.ContainsAny(dec, `/\`) || hasControlOrFormat(dec) {
			return "", false
		}
		kept = append(kept, seg)
	}
	normPath := ""
	if len(kept) > 0 {
		normPath = "/" + strings.Join(kept, "/")
	}
	out := scheme + "://" + authority + normPath
	return out, len(out) <= MaxRemoteURLLen
}

func NormalizeCloudKind(kind string) string {
	return strings.ToLower(strings.TrimSpace(kind))
}

func NormalizeEmbyKind(kind string) string {
	k := strings.ToLower(strings.TrimSpace(kind))
	if k == "" || k == "emby" {
		return "emby"
	}
	if k == "jellyfin" {
		return "jellyfin"
	}
	return ""
}

func IsAllowedCloudAuth(kind, authMode string) bool {
	k := NormalizeCloudKind(kind)
	m := strings.ToLower(strings.TrimSpace(authMode))
	switch k {
	case "webdav":
		return m == "basic" || m == "none"
	case "openlist":
		return m == "password" || m == "token" || m == "none"
	case "115_open":
		return m == "pkce"
	default:
		return false
	}
}

func IsAllowedEmbyAuth(kind, authMode string) bool {
	if NormalizeEmbyKind(kind) == "" {
		return false
	}
	m := strings.ToLower(strings.TrimSpace(authMode))
	return m == "api_key" || m == "token" || m == "password"
}

func NormalizeCloudPath(raw string) string {
	s := strings.ReplaceAll(strings.TrimSpace(raw), "\\", "/")
	if s == "" {
		return "/"
	}
	parts := strings.Split(s, "/")
	var kept []string
	for _, seg := range parts {
		if seg == "" || seg == "." || hasControlOrFormat(seg) {
			continue
		}
		if seg == ".." {
			if len(kept) > 0 {
				kept = kept[:len(kept)-1]
			}
			continue
		}
		kept = append(kept, seg)
	}
	if len(kept) == 0 {
		return "/"
	}
	return "/" + strings.Join(kept, "/")
}

func FitsPairingPayloadLimit(rawJSON []byte) bool {
	if len(rawJSON) > MaxPairingPayloadBytes {
		return false
	}
	return len(utf16.Encode([]rune(string(rawJSON)))) <= MaxPairingPayloadBytes
}

func ValidateCloudDrivePayload(p CloudDrivePayload) (CloudDrivePayload, error) {
	p.ID = strings.TrimSpace(p.ID)
	p.Kind = NormalizeCloudKind(p.Kind)
	p.AuthMode = strings.ToLower(strings.TrimSpace(p.AuthMode))
	p.Name = strings.TrimSpace(p.Name)
	p.Username = strings.TrimSpace(p.Username)
	p.ClientID = strings.TrimSpace(p.ClientID)
	if !IsAllowedCloudAuth(p.Kind, p.AuthMode) {
		return p, fmt.Errorf("不支持的网盘协议或鉴权方式：%s/%s", p.Kind, p.AuthMode)
	}
	if !validRequiredField(p.ID, MaxRemoteIDLen) {
		return p, errors.New("网盘标识无效")
	}
	if p.Name == "" {
		switch p.Kind {
		case "115_open":
			p.Name = "115 网盘"
		case "openlist":
			p.Name = "OpenList"
		default:
			p.Name = "WebDAV"
		}
	}
	if !validRequiredField(p.Name, MaxRemoteNameLen) {
		return p, errors.New("网盘名称无效或过长")
	}
	if p.Kind == "115_open" {
		p.BaseURL = open115DefaultAPIBaseURL
		p.RootPath = "0"
	} else {
		norm, ok := ValidateRemoteBaseURL(p.BaseURL)
		if !ok {
			return p, errors.New("网盘地址无效，请填写 http(s)://主机[:端口][/路径]")
		}
		p.BaseURL = norm
		p.RootPath = NormalizeCloudPath(p.RootPath)
	}
	if !validOptionalField(p.Username, MaxRemoteIdentityLen) ||
		!validOptionalField(p.ClientID, MaxRemoteIdentityLen) ||
		!validOptionalField(p.RootPath, MaxRemotePathLen) ||
		!validOptionalField(p.Secret, MaxRemoteSecretLen) {
		return p, errors.New("网盘字段过长或包含非法字符")
	}
	if p.AuthMode == "none" {
		p.Secret = ""
	}
	return p, nil
}

func ValidateEmbyServerPayload(p EmbyServerPayload) (EmbyServerPayload, error) {
	p.ID = strings.TrimSpace(p.ID)
	p.Kind = NormalizeEmbyKind(p.Kind)
	p.AuthMode = strings.ToLower(strings.TrimSpace(p.AuthMode))
	p.Name = strings.TrimSpace(p.Name)
	p.Username = strings.TrimSpace(p.Username)
	p.UserID = strings.TrimSpace(p.UserID)
	if !IsAllowedEmbyAuth(p.Kind, p.AuthMode) {
		return p, fmt.Errorf("不支持的媒体库类型或鉴权方式：%s/%s", p.Kind, p.AuthMode)
	}
	if !validRequiredField(p.ID, MaxRemoteIDLen) {
		return p, errors.New("服务器标识无效")
	}
	if p.Name == "" {
		if p.Kind == "jellyfin" {
			p.Name = "Jellyfin"
		} else {
			p.Name = "Emby"
		}
	}
	if !validRequiredField(p.Name, MaxRemoteNameLen) {
		return p, errors.New("服务器名称无效或过长")
	}
	norm, ok := ValidateRemoteBaseURL(p.BaseURL)
	if !ok {
		return p, errors.New("服务器地址无效，请填写 http(s)://主机[:端口][/emby]")
	}
	p.BaseURL = norm
	if !validOptionalField(p.Username, MaxRemoteIdentityLen) ||
		!validOptionalField(p.UserID, MaxRemoteIdentityLen) ||
		!validOptionalField(p.Secret, MaxRemoteSecretLen) {
		return p, errors.New("服务器字段过长或包含非法字符")
	}
	return p, nil
}

// ScopedSecret returns the persisted secret only when kind, base_url, and auth_mode all match.
func ScopedSecret(m RemoteSecretMap, id, kind, baseURL, authMode string) string {
	env, ok := m[id]
	if !ok || env.Secret == "" {
		return ""
	}
	if !strings.EqualFold(env.Kind, kind) || !strings.EqualFold(env.AuthMode, authMode) ||
		strings.TrimRight(env.BaseURL, "/") != strings.TrimRight(baseURL, "/") {
		return ""
	}
	return env.Secret
}

func newNoRedirectClient(timeout time.Duration) *http.Client {
	return &http.Client{
		Timeout: timeout,
		CheckRedirect: func(*http.Request, []*http.Request) error {
			return http.ErrUseLastResponse
		},
	}
}

func ProbeCloudDrive(ctx context.Context, p CloudDrivePayload) (string, error) {
	clean, err := ValidateCloudDrivePayload(p)
	if err != nil {
		return "", err
	}
	if clean.Kind == "115_open" {
		if clean.ClientID == "" {
			return "已校验格式（未填 client_id；同步后可在头显补充并扫码）", nil
		}
		return "已校验格式（115 需在头显端网盘页扫码完成授权）", nil
	}
	client := newNoRedirectClient(6 * time.Second)
	if clean.Kind == "webdav" {
		req, err := http.NewRequestWithContext(ctx, "PROPFIND", clean.BaseURL+"/", strings.NewReader(`<?xml version="1.0"?><d:propfind xmlns:d="DAV:"><d:prop><d:resourcetype/></d:prop></d:propfind>`))
		if err != nil {
			return "", err
		}
		req.Header.Set("Depth", "0")
		req.Header.Set("Content-Type", "application/xml")
		req.Header.Set("User-Agent", remoteMediaUserAgent)
		if clean.AuthMode == "basic" {
			req.Header.Set("Authorization", "Basic "+base64.StdEncoding.EncodeToString([]byte(clean.Username+":"+clean.Secret)))
		}
		resp, err := client.Do(req)
		if err != nil {
			return "", fmt.Errorf("无法连接 WebDAV：%w", err)
		}
		_, _ = io.Copy(io.Discard, io.LimitReader(resp.Body, 8192))
		resp.Body.Close()
		if resp.StatusCode == 207 || resp.StatusCode == 200 || resp.StatusCode == 204 {
			return "WebDAV 连接正常", nil
		}
		if resp.StatusCode == 401 || resp.StatusCode == 403 {
			return "", errors.New("WebDAV 鉴权失败，请检查用户名密码")
		}
		return "", fmt.Errorf("WebDAV 返回 HTTP %d", resp.StatusCode)
	}

	// OpenList / AList
	token := ""
	if clean.AuthMode == "token" {
		token = clean.Secret
	} else if clean.AuthMode == "password" {
		body, _ := json.Marshal(map[string]string{"username": clean.Username, "password": clean.Secret})
		req, err := http.NewRequestWithContext(ctx, http.MethodPost, clean.BaseURL+"/api/auth/login", bytes.NewReader(body))
		if err != nil {
			return "", err
		}
		req.Header.Set("Content-Type", "application/json")
		resp, err := client.Do(req)
		if err != nil {
			return "", fmt.Errorf("无法连接 OpenList：%w", err)
		}
		raw, _ := io.ReadAll(io.LimitReader(resp.Body, 16384))
		resp.Body.Close()
		var loginResp struct {
			Code    int    `json:"code"`
			Message string `json:"message"`
			Data    struct {
				Token string `json:"token"`
			} `json:"data"`
		}
		if json.Unmarshal(raw, &loginResp) != nil || loginResp.Code != 200 || loginResp.Data.Token == "" {
			if loginResp.Message != "" {
				return "", errors.New("OpenList 登录失败：" + loginResp.Message)
			}
			return "", fmt.Errorf("OpenList 登录失败 (HTTP %d)", resp.StatusCode)
		}
		token = loginResp.Data.Token
	}
	listBody, _ := json.Marshal(map[string]any{"path": clean.RootPath, "page": 1, "per_page": 1, "refresh": false})
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, clean.BaseURL+"/api/fs/list", bytes.NewReader(listBody))
	if err != nil {
		return "", err
	}
	req.Header.Set("Content-Type", "application/json")
	if token != "" {
		req.Header.Set("Authorization", token)
	}
	resp, err := client.Do(req)
	if err != nil {
		return "", fmt.Errorf("无法读取 OpenList 目录：%w", err)
	}
	raw, _ := io.ReadAll(io.LimitReader(resp.Body, 16384))
	resp.Body.Close()
	var listResp struct {
		Code    int    `json:"code"`
		Message string `json:"message"`
	}
	if json.Unmarshal(raw, &listResp) != nil || listResp.Code != 200 {
		if listResp.Message != "" {
			return "", errors.New("OpenList 返回：" + listResp.Message)
		}
		return "", fmt.Errorf("OpenList 返回 HTTP %d", resp.StatusCode)
	}
	return "OpenList 连接正常", nil
}

// EmbyAuthExchangeResult contains the non-password token/user obtained after verifying an Emby server.
type EmbyAuthExchangeResult struct {
	Kind       string
	ServerName string
	UserID     string
	AuthMode   string // api_key | token (never password)
	Secret     string
}

func AuthenticateAndProbeEmby(ctx context.Context, p EmbyServerPayload, deviceID string) (EmbyAuthExchangeResult, error) {
	var out EmbyAuthExchangeResult
	clean, err := ValidateEmbyServerPayload(p)
	if err != nil {
		return out, err
	}
	client := newNoRedirectClient(6 * time.Second)
	authHdr := func(tok string) string {
		h := fmt.Sprintf(`MediaBrowser Client="ABPlayer", Device="Desktop", DeviceId="%s", Version="1.2"`, sanitizeHeaderPart(deviceID))
		if tok != "" {
			h += fmt.Sprintf(`, Token="%s"`, sanitizeHeaderPart(tok))
		}
		return h
	}
	reqPub, err := http.NewRequestWithContext(ctx, http.MethodGet, clean.BaseURL+"/System/Info/Public", nil)
	if err != nil {
		return out, err
	}
	reqPub.Header.Set("Authorization", authHdr(""))
	respPub, err := client.Do(reqPub)
	if err != nil {
		return out, fmt.Errorf("无法连接 Emby：%w", err)
	}
	rawPub, _ := io.ReadAll(io.LimitReader(respPub.Body, 32768))
	respPub.Body.Close()
	if respPub.StatusCode >= 400 {
		return out, fmt.Errorf("Emby 返回 HTTP %d", respPub.StatusCode)
	}
	var pub struct {
		ProductName string `json:"ProductName"`
		ServerName  string `json:"ServerName"`
	}
	_ = json.Unmarshal(rawPub, &pub)
	out.Kind = "emby"
	if strings.Contains(strings.ToLower(pub.ProductName), "jellyfin") {
		out.Kind = "jellyfin"
	}
	out.ServerName = strings.TrimSpace(pub.ServerName)

	if clean.AuthMode == "password" {
		body, _ := json.Marshal(map[string]string{"Username": clean.Username, "Pw": clean.Secret})
		req, err := http.NewRequestWithContext(ctx, http.MethodPost, clean.BaseURL+"/Users/AuthenticateByName", bytes.NewReader(body))
		if err != nil {
			return out, err
		}
		req.Header.Set("Content-Type", "application/json")
		req.Header.Set("Authorization", authHdr(""))
		resp, err := client.Do(req)
		if err != nil {
			return out, fmt.Errorf("Emby 登录失败：%w", err)
		}
		raw, _ := io.ReadAll(io.LimitReader(resp.Body, 32768))
		resp.Body.Close()
		if resp.StatusCode == 401 || resp.StatusCode == 403 {
			return out, errors.New("Emby 用户名或密码错误")
		}
		var ar struct {
			AccessToken string `json:"AccessToken"`
			User        struct {
				ID string `json:"Id"`
			} `json:"User"`
		}
		if json.Unmarshal(raw, &ar) != nil || ar.AccessToken == "" || ar.User.ID == "" {
			return out, fmt.Errorf("Emby 登录响应无效 (HTTP %d)", resp.StatusCode)
		}
		out.AuthMode = "token"
		out.Secret = ar.AccessToken
		out.UserID = ar.User.ID
		return out, nil
	}

	if clean.Secret == "" {
		return out, errors.New("缺少 API Key 或访问令牌")
	}
	userID := clean.UserID
	if userID != "" {
		req, err := http.NewRequestWithContext(ctx, http.MethodGet, clean.BaseURL+"/Users/"+url.PathEscape(userID), nil)
		if err != nil {
			return out, err
		}
		req.Header.Set("Authorization", authHdr(clean.Secret))
		req.Header.Set("X-Emby-Token", clean.Secret)
		resp, err := client.Do(req)
		if err != nil {
			return out, fmt.Errorf("Emby 验证失败：%w", err)
		}
		_, _ = io.Copy(io.Discard, io.LimitReader(resp.Body, 8192))
		resp.Body.Close()
		if resp.StatusCode == 401 || resp.StatusCode == 403 {
			return out, errors.New("API Key 或令牌无效")
		}
		if resp.StatusCode >= 400 {
			return out, fmt.Errorf("Emby 验证返回 HTTP %d", resp.StatusCode)
		}
	} else {
		req, err := http.NewRequestWithContext(ctx, http.MethodGet, clean.BaseURL+"/Users", nil)
		if err != nil {
			return out, err
		}
		req.Header.Set("Authorization", authHdr(clean.Secret))
		req.Header.Set("X-Emby-Token", clean.Secret)
		resp, err := client.Do(req)
		if err != nil {
			return out, fmt.Errorf("Emby 读取用户列表失败：%w", err)
		}
		raw, _ := io.ReadAll(io.LimitReader(resp.Body, 65536))
		resp.Body.Close()
		if resp.StatusCode == 401 || resp.StatusCode == 403 {
			return out, errors.New("API Key 无效或无权读取用户列表")
		}
		var users []struct {
			ID   string `json:"Id"`
			Name string `json:"Name"`
		}
		_ = json.Unmarshal(raw, &users)
		for _, u := range users {
			if u.ID == "" {
				continue
			}
			if clean.Username != "" && strings.EqualFold(u.Name, clean.Username) {
				userID = u.ID
				break
			}
			if userID == "" {
				userID = u.ID
			}
		}
		if userID == "" {
			return out, errors.New("未找到可用用户，请填写用户名或 UserId")
		}
	}
	out.AuthMode = clean.AuthMode
	out.Secret = clean.Secret
	out.UserID = userID
	return out, nil
}

func sanitizeHeaderPart(s string) string {
	var b strings.Builder
	for _, r := range s {
		if r < 0x20 || r >= 0x7f || r == '"' || r == '\\' || r == ',' {
			continue
		}
		b.WriteRune(r)
	}
	if b.Len() == 0 {
		return "abplayer"
	}
	return b.String()
}
