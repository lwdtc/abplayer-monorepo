package apk

import (
	"os"

	"golang.org/x/sys/windows"
)

// Allow the signer, manifest reader and ADB to read the file, but deny
// writers and rename/delete access throughout verification and installation.
func openInstallCopy(path string) (*os.File, error) {
	name, err := windows.UTF16PtrFromString(path)
	if err != nil {
		return nil, err
	}
	h, err := windows.CreateFile(name, windows.GENERIC_READ, windows.FILE_SHARE_READ,
		nil, windows.OPEN_EXISTING, windows.FILE_FLAG_OPEN_REPARSE_POINT, 0)
	if err != nil {
		return nil, err
	}
	return os.NewFile(uintptr(h), path), nil
}
