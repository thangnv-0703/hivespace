// Package authxtest is a token issuer for tests: discovery and a JWKS for an ES256 key over httptest, and tokens shaped
// like Identity's (sub, role, iss, exp; no aud).
package authxtest

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"encoding/base64"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"sync"
	"testing"
	"time"

	"github.com/golang-jwt/jwt/v5"
)

// Issuer serves one signing key. Rotate replaces it.
type Issuer struct {
	t      testing.TB
	server *httptest.Server

	mu  sync.Mutex
	key *ecdsa.PrivateKey
	kid string
}

// New starts an issuer that stops with the test.
func New(t testing.TB) *Issuer {
	t.Helper()
	i := &Issuer{t: t}
	i.Rotate("key-1")
	mux := http.NewServeMux()
	mux.HandleFunc("/.well-known/openid-configuration", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, map[string]any{"issuer": i.URL(), "jwks_uri": i.URL() + ".well-known/jwks"})
	})
	mux.HandleFunc("/.well-known/jwks", func(w http.ResponseWriter, _ *http.Request) {
		i.mu.Lock()
		defer i.mu.Unlock()
		point, err := i.key.PublicKey.Bytes()
		if err != nil {
			t.Error(err)
		}
		// The uncompressed point is 0x04, then X and Y of 32 bytes each.
		writeJSON(w, map[string]any{"keys": []map[string]string{{
			"kty": "EC", "crv": "P-256", "alg": "ES256", "use": "sig", "kid": i.kid,
			"x": base64.RawURLEncoding.EncodeToString(point[1:33]),
			"y": base64.RawURLEncoding.EncodeToString(point[33:]),
		}}})
	})
	i.server = httptest.NewServer(mux)
	t.Cleanup(i.server.Close)
	return i
}

func writeJSON(w http.ResponseWriter, body any) {
	w.Header().Set("content-type", "application/json")
	_ = json.NewEncoder(w).Encode(body)
}

// URL is the issuer, with the trailing slash Identity writes.
func (i *Issuer) URL() string { return i.server.URL + "/" }

// MetadataURL is the discovery document.
func (i *Issuer) MetadataURL() string { return i.URL() + ".well-known/openid-configuration" }

// Rotate publishes a new key under the key id.
func (i *Issuer) Rotate(kid string) {
	key := NewKey(i.t)
	i.mu.Lock()
	defer i.mu.Unlock()
	i.key, i.kid = key, kid
}

// Claims are an hour-long token's claims for a subject with the role claim as given (a string or a list).
func (i *Issuer) Claims(sub string, role any) jwt.MapClaims {
	return jwt.MapClaims{"iss": i.URL(), "sub": sub, "role": role, "exp": time.Now().Add(time.Hour).Unix()}
}

// Token signs the claims with the published key.
func (i *Issuer) Token(claims jwt.MapClaims) string {
	i.mu.Lock()
	defer i.mu.Unlock()
	return Sign(i.t, i.key, i.kid, claims)
}

// NewKey is a fresh ES256 key.
func NewKey(t testing.TB) *ecdsa.PrivateKey {
	t.Helper()
	key, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	return key
}

// Sign signs the claims with any key under any key id.
func Sign(t testing.TB, key *ecdsa.PrivateKey, kid string, claims jwt.MapClaims) string {
	t.Helper()
	token := jwt.NewWithClaims(jwt.SigningMethodES256, claims)
	token.Header["kid"] = kid
	signed, err := token.SignedString(key)
	if err != nil {
		t.Fatal(err)
	}
	return signed
}
