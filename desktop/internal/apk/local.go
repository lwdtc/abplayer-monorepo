package apk

import (
	"cmp"
	"context"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"slices"
	"strings"
	"time"

	"ab-player-desktop/internal/adb"
)

type LocalAPK struct {
	Path, Name  string
	Size        int64
	ModTime     time.Time
	Adjacent    bool
	Version     string
	VersionCode int
}

// LocalAPKs is an immutable snapshot. A remembered Quest path or a developer
// build is a manual fallback only, never an unattended install candidate.
type LocalAPKs struct {
	Quest, Pico []LocalAPK
	HasPlugin   bool
}

func (p LocalAPKs) For(pico bool) []LocalAPK {
	if pico {
		return p.Pico
	}
	return p.Quest
}

// The hardware poller owns the cache. Keep metadata for the last poll only,
// including negative results. A cached match never substitutes for verification.
type LocalScanner struct {
	cache map[string]scanEntry
}

type scanEntry struct {
	size   int64
	mtime  time.Time
	player adb.PlayerAPK
	plugin bool
}

// Downloaders may append a numeric collision suffix, or replace .apk with .1.
// A matching name only qualifies a file for manifest inspection.
var localAPKName = regexp.MustCompile(`(?i)(\.apk(\.[0-9]+)*|\.1)$`)

func (s *LocalScanner) Discover(abPlayerDir, remembered string) LocalAPKs {
	dir := ""
	if exe, err := os.Executable(); err == nil {
		dir = filepath.Dir(exe)
	}
	return s.scan(dir, abPlayerDir, remembered)
}

func (s *LocalScanner) scan(dir, abPlayerDir, remembered string) LocalAPKs {
	var found LocalAPKs
	next := make(map[string]scanEntry)
	add := func(path string, adjacent bool) {
		info, err := os.Lstat(path)
		if err != nil || !info.Mode().IsRegular() || info.Size() == 0 {
			return
		}
		entry, ok := s.cache[path]
		if !ok || entry.size != info.Size() || !entry.mtime.Equal(info.ModTime()) {
			player, err := adb.InspectPlayerAPK(path)
			entry = scanEntry{size: info.Size(), mtime: info.ModTime(), player: player, plugin: errors.Is(err, adb.ErrProviderAPK)}
		}
		next[path] = entry
		if adjacent && entry.plugin {
			found.HasPlugin = true
		}
		if entry.player.VersionCode == 0 || (!adjacent && entry.player.Pico) {
			return
		}
		p := LocalAPK{Path: path, Name: info.Name(), Size: entry.size, ModTime: entry.mtime,
			Adjacent: adjacent, Version: entry.player.Version, VersionCode: entry.player.VersionCode}
		if entry.player.Pico {
			found.Pico = append(found.Pico, p)
		} else {
			found.Quest = append(found.Quest, p)
		}
	}
	if dir != "" {
		files, _ := os.ReadDir(dir)
		for _, file := range files {
			if file.Type().IsRegular() && localAPKName.MatchString(file.Name()) {
				add(filepath.Join(dir, file.Name()), true)
			}
		}
	}
	if len(found.Quest) == 0 && remembered != "" {
		add(remembered, false)
	}
	if len(found.Quest) == 0 && abPlayerDir != "" {
		for _, name := range []string{"ABPlayer-Release.apk", "ABPlayer.apk"} {
			add(filepath.Join(abPlayerDir, "Build", name), false)
			if len(found.Quest) != 0 {
				break
			}
		}
	}
	s.cache = next
	// ReadDir provides the deterministic tie-break for duplicate versions.
	newest := func(a, b LocalAPK) int { return cmp.Compare(b.VersionCode, a.VersionCode) }
	slices.SortStableFunc(found.Quest, newest)
	slices.SortStableFunc(found.Pico, newest)
	return found
}

func (u *Updater) HasReleasePin() bool {
	return validDigest(u.certPin)
}

// Verify only on demand, outside the UI and hardware polling loops. Skip
// untrusted lookalikes even when they advertise a higher versionCode.
func (u *Updater) VerifiedSibling(ctx context.Context, candidates []LocalAPK, pico bool, installedCode int) (*VerifiedAPK, error) {
	if !u.HasReleasePin() {
		return nil, errors.New("此桌面端未配置正式签名，请手动选择安装包")
	}
	var copyErr error
	for _, candidate := range candidates {
		if err := ctx.Err(); err != nil {
			return nil, err
		}
		if !candidate.Adjacent || candidate.VersionCode <= installedCode {
			continue
		}
		info, err := os.Lstat(candidate.Path)
		if err != nil || !info.Mode().IsRegular() || info.Size() != candidate.Size || !info.ModTime().Equal(candidate.ModTime) {
			continue
		}
		p, err := installCopy(ctx, candidate)
		if err != nil {
			copyErr = err
			continue
		}
		signer, err := u.signer(p.InstallPath())
		if err != nil || !strings.EqualFold(signer, u.certPin) {
			p.Close()
			continue
		}
		player, err := adb.InspectPlayerAPK(p.InstallPath())
		if err == nil && player.Pico == pico && player.VersionCode == candidate.VersionCode && ctx.Err() == nil {
			p.Source.Version = player.Version
			return p, nil
		}
		p.Close()
	}
	if err := ctx.Err(); err != nil {
		return nil, err
	}
	if copyErr != nil {
		return nil, fmt.Errorf("准备 APK 安装副本失败: %w", copyErr)
	}
	return nil, errors.New("未找到通过签名校验的同目录更新包，请选择对应头显的正式版 APK")
}
