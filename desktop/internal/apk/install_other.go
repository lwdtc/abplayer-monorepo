//go:build !windows

package apk

import "os"

func openInstallCopy(path string) (*os.File, error) {
	return os.Open(path)
}
