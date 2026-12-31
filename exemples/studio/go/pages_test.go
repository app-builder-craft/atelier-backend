package main

import "testing"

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
