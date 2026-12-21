package apk

import (
	"context"
	"errors"
	"fmt"
	"io"
	"os"
	"strings"
)

// VerifiedAPK keeps the independent .apk open until ADB exits. Source is
// only for the UI. Never hand its path back to the installer.
type VerifiedAPK struct {
	Source LocalAPK
	file   *os.File
}

func (p *VerifiedAPK) InstallPath() string { return p.file.Name() }

func (p *VerifiedAPK) Close() error {
	return errors.Join(p.file.Close(), os.Remove(p.file.Name()))
}

// Always copy, including .apk and numbered downloads. A hard link would
// still share writes with a downloader updating the original in place.
func installCopy(ctx context.Context, source LocalAPK) (*VerifiedAPK, error) {
	if err := ctx.Err(); err != nil {
		return nil, err
	}
	src, err := os.Open(source.Path)
	if err != nil {
		return nil, err
	}
	defer src.Close()
	info, err := src.Stat()
	if err != nil || !info.Mode().IsRegular() || info.Size() <= 0 || info.Size() != source.Size || !info.ModTime().Equal(source.ModTime) {
		return nil, errors.New("安装包已变化，请重新选择")
	}
	dst, err := os.CreateTemp("", "abplayer-install-*.apk")
	if err != nil {
		return nil, err
	}
	path := dst.Name()
	keep := false
	defer func() {
		if !keep {
			os.Remove(path)
		}
	}()
	// Bound the copy to the inspected length even if the download grows.
	_, copyErr := io.CopyN(dst, src, source.Size)
	written, statErr := dst.Stat()
	if err := errors.Join(copyErr, statErr, dst.Close(), ctx.Err()); err != nil {
		return nil, err
	}
	locked, err := openInstallCopy(path)
	if err != nil {
		return nil, err
	}
	current, err := locked.Stat()
	if err != nil || !os.SameFile(written, current) || !current.Mode().IsRegular() || current.Size() != source.Size {
		locked.Close()
		return nil, errors.New("安装副本已变化")
	}
	keep = true
	return &VerifiedAPK{Source: source, file: locked}, nil
}

// The download cache is a mutable path too. Verify both the release manifest
// and the pinned signer on the same copy that will be passed to ADB.
func (u *Updater) VerifiedDownload(ctx context.Context, path string, asset *ReleaseAsset) (*VerifiedAPK, error) {
	if !u.HasReleasePin() || asset == nil || !validDigest(asset.SHA256) {
		return nil, errors.New("缺少正式签名或有效的 APK 清单")
	}
	info, err := os.Lstat(path)
	if err != nil || !info.Mode().IsRegular() {
		return nil, errors.New("无法读取已下载的 APK")
	}
	p, err := installCopy(ctx, LocalAPK{Path: path, Name: info.Name(), Size: info.Size(), ModTime: info.ModTime()})
	if err != nil {
		return nil, fmt.Errorf("准备 APK 安装副本失败: %w", err)
	}
	if sum, err := sha256File(p.InstallPath()); err != nil || !strings.EqualFold(sum, asset.SHA256) {
		p.Close()
		return nil, errors.New("安装副本与 APK 清单不一致")
	}
	if signer, err := u.signer(p.InstallPath()); err != nil || !strings.EqualFold(signer, u.certPin) {
		p.Close()
		return nil, errors.New("安装副本未通过签名校验")
	}
	if err := ctx.Err(); err != nil {
		p.Close()
		return nil, err
	}
	return p, nil
}
