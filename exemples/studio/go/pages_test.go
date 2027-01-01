package main

import (
	"bytes"
	"encoding/binary"
	"hash/crc32"
	"image"
	"image/png"
	"testing"
)

func TestVersionMobile(t *testing.T) {
	for _, cas := range []struct {
		agent   string
		version int64
	}{
		{"LuciolesAndroid/18", 18},
		{"example.studio.mobile/19", 19},
		{"studio_mobile+demo/20 complément/21", 20},
		{"n/2147483647", 2147483647},
		{"", 0},
		{"curl/8.7.1", 0},
		{"Mozilla/5.0 (Linux; Android 16) Chrome/142.0 Mobile Safari/537.36", 0},
		{"Mozilla/5.0 example.studio.mobile/19", 0},
		{"studio:mobile/19", 0},
		{"studio/0", 0},
		{"studio/+19", 0},
		{"studio/-19", 0},
		{"studio/19abc", 0},
		{"studio/2147483648", 0},
	} {
		if version := versionMobile(cas.agent); version != cas.version {
			t.Errorf("versionMobile(%q) = %d, attendu %d", cas.agent, version, cas.version)
		}
	}
}

func TestImagePageValide(t *testing.T) {
	var fichier bytes.Buffer
	if err := png.Encode(&fichier, image.NewGray(image.Rect(0, 0, 16, 16))); err != nil {
		t.Fatal(err)
	}
	pourDimensions := func(largeur, hauteur uint32) []byte {
		octets := bytes.Clone(fichier.Bytes())
		binary.BigEndian.PutUint32(octets[16:20], largeur)
		binary.BigEndian.PutUint32(octets[20:24], hauteur)
		binary.BigEndian.PutUint32(octets[29:33], crc32.ChecksumIEEE(octets[12:29]))
		return octets
	}
	for _, c := range []struct {
		nom     string
		octets  []byte
		accepte bool
	}{
		{"PNG de la page", fichier.Bytes(), true},
		{"dimensions à la borne", pourDimensions(2048, 1024), true},
		{"trop large", pourDimensions(2049, 1), false},
		{"trop de pixels", pourDimensions(2048, 1025), false},
		{"trop d’octets", append(bytes.Clone(fichier.Bytes()), make([]byte, 256*1024)...), false},
	} {
		t.Run(c.nom, func(t *testing.T) {
			if imagePageValide(c.octets) != c.accepte {
				t.Fatalf("PNG : validation attendue %t", c.accepte)
			}
		})
	}
}
