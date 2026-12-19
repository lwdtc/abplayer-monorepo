// Package testapk writes small unsigned APK fixtures for the desktop tests.
package testapk

import (
	"archive/zip"
	"encoding/binary"
	"os"
	"testing"
)

// A minimal Android binary XML root with a UTF-8 string pool.
func manifest(pkg string, code int) []byte {
	put := binary.LittleEndian.PutUint32
	text := []string{"manifest", "package", pkg, "versionName", "1.2.3", "versionCode"}
	base := 28 + 4*len(text)
	pool := make([]byte, base)
	put(pool, 28<<16|1)
	put(pool[8:], uint32(len(text)))
	put(pool[16:], 256)
	put(pool[20:], uint32(base))
	for i, s := range text {
		put(pool[28+i*4:], uint32(len(pool)-base))
		pool = append(pool, byte(len(s)), byte(len(s)))
		pool = append(pool, s...)
		pool = append(pool, 0)
	}
	put(pool[4:], uint32(len(pool)))
	root := make([]byte, 36+3*20)
	put(root, 16<<16|0x102)
	put(root[4:], uint32(len(root)))
	put(root[24:], 20<<16|20)
	put(root[28:], 3)
	for i, val := range []uint32{2, 4, uint32(code)} {
		attr := root[36+i*20:]
		put(attr, 0xffffffff)
		put(attr[4:], uint32(1+2*i))
		put(attr[8:], 0xffffffff)
		attr[15] = 3
		put(attr[16:], val)
	}
	root[36+2*20+15] = 0x10
	xml := make([]byte, 8)
	put(xml, 8<<16|3)
	put(xml[4:], uint32(8+len(pool)+len(root)))
	return append(append(xml, pool...), root...)
}

func Write(t testing.TB, path, pkg string, code int, libs ...string) {
	t.Helper()
	f, err := os.Create(path)
	if err != nil {
		t.Fatal(err)
	}
	defer f.Close()
	z := zip.NewWriter(f)
	for _, file := range append(libs, "AndroidManifest.xml") {
		w, err := z.Create(file)
		if err != nil {
			t.Fatal(err)
		}
		payload := []byte{1}
		if file == "AndroidManifest.xml" {
			payload = manifest(pkg, code)
		}
		if _, err := w.Write(payload); err != nil {
			t.Fatal(err)
		}
	}
	if err := z.Close(); err != nil {
		t.Fatal(err)
	}
}
