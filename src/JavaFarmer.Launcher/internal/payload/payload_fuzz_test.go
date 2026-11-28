package payload

import (
	"bytes"
	"os"
	"path/filepath"
	"testing"
	"time"
)

func TestStudiosPreservedAndConfigExecutablesRejected(t *testing.T) {
	if !IsStudioAsset("BepInEx/plugins/JavaFarmer/studios/vscode/Code.exe") {
		t.Fatal("expected studio asset detection for Code.exe")
	}
	if IsCode("BepInEx/plugins/JavaFarmer/studios/vscode/Code.exe") {
		t.Fatal("studio assets should use fast size check instead of per-launch SHA-256")
	}
	if ShouldRemoveUnexpected("BepInEx/plugins/JavaFarmer/studios/vscode-data/User/settings.json") {
		t.Fatal("expected portable vscode-data user files to be preserved")
	}
	if ShouldRemoveUnexpected("BepInEx/plugins/JavaFarmer/studios/r-library/tidyverse/R/tidyverse") {
		t.Fatal("expected portable r-library files to be preserved")
	}
	if !ShouldRemoveUnexpected("BepInEx/config/evil.dll") {
		t.Fatal("expected unexpected DLL inside BepInEx/config to be removed")
	}
	if !ShouldRemoveUnexpected("BepInEx/plugins/stray.txt") {
		t.Fatal("expected unexpected file inside strict BepInEx/plugins to be removed")
	}
}

func TestBuildZipRejectsEscapingSymlinkInStudios(t *testing.T) {
	stage := t.TempDir()
	outside := filepath.Join(t.TempDir(), "secret.txt")
	if err := os.WriteFile(outside, []byte("topsecret"), 0o644); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(stage, "Game.exe"), []byte("MZ"), 0o644); err != nil {
		t.Fatal(err)
	}
	studioDir := filepath.Join(stage, "BepInEx", "plugins", "JavaFarmer", "studios", "vscode")
	if err := os.MkdirAll(studioDir, 0o755); err != nil {
		t.Fatal(err)
	}
	internalTarget := filepath.Join(studioDir, "real.txt")
	if err := os.WriteFile(internalTarget, []byte("ok"), 0o644); err != nil {
		t.Fatal(err)
	}
	_ = os.Symlink(outside, filepath.Join(studioDir, "escape_link.txt"))
	_ = os.Symlink(internalTarget, filepath.Join(studioDir, "internal_link.txt"))

	var buf bytes.Buffer
	m, err := BuildZip(&buf, stage, BuildOptions{
		Name:    "JavaFarmer",
		Release: "test",
		Exe:     "Game.exe",
		ModTime: time.Unix(1700000000, 0),
	})
	if err != nil {
		t.Fatalf("BuildZip failed: %v", err)
	}
	for _, f := range m.Files {
		if filepath.Base(f.Path) == "escape_link.txt" {
			t.Fatalf("escaping symlink should never be bundled into payload zip: %s", f.Path)
		}
	}
}

func FuzzValidPath(f *testing.F) {
	seeds := []string{
		"", ".", "..", "../a", "/abs", "a\\b", "C:a", "a/b.", "a/b ",
		".javafarmer/manifest.json", "BepInEx/plugins/JavaFarmer/studios/vscode/Code.exe",
		"a\x00b", "a//b", "Game.exe",
	}
	for _, s := range seeds {
		f.Add(s)
	}
	f.Fuzz(func(t *testing.T, p string) {
		ok := ValidPath(p)
		if ok {
			if p == "" || p[0] == '/' || bytes.Contains([]byte(p), []byte{'\\'}) || bytes.Contains([]byte(p), []byte{0}) {
				t.Fatalf("ValidPath accepted unsafe path: %q", p)
			}
		}
	})
}

func FuzzReadTrailer(f *testing.F) {
	f.Add([]byte("short"))
	f.Add(bytes.Repeat([]byte("A"), TrailerSize+16))
	f.Fuzz(func(t *testing.T, data []byte) {
		_, _ = ReadTrailer(bytes.NewReader(data), int64(len(data)))
	})
}
