package authx_test

import (
	"context"
	"errors"
	"slices"
	"testing"
	"time"

	"github.com/golang-jwt/jwt/v5"

	"hivespace.dev/libs/go/authx"
	"hivespace.dev/libs/go/authx/authxtest"
)

func newValidator(t *testing.T, issuer, metadataURL string) *authx.Validator {
	t.Helper()
	v, err := authx.NewValidator(t.Context(), issuer, metadataURL)
	if err != nil {
		t.Fatal(err)
	}
	return v
}

func TestValidTokenGivesSubjectAndRoles(t *testing.T) {
	issuer := authxtest.New(t)
	v := newValidator(t, issuer.URL(), issuer.MetadataURL())

	tests := []struct {
		name  string
		claim any
		roles []string
	}{
		{"one role is a string", "Seller", []string{"Seller"}},
		{"several roles are a list", []string{"Buyer", "Seller"}, []string{"Buyer", "Seller"}},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			claims, err := v.Validate(context.Background(), issuer.Token(issuer.Claims("user-1", tt.claim)))
			if err != nil {
				t.Fatal(err)
			}
			if claims.Sub != "user-1" || !slices.Equal(claims.Roles, tt.roles) || !claims.HasRole("Seller") {
				t.Fatalf("got %+v", claims)
			}
		})
	}
}

func TestTheIssuerMayBeConfiguredWithoutTheTrailingSlash(t *testing.T) {
	issuer := authxtest.New(t)
	v := newValidator(t, issuer.URL()[:len(issuer.URL())-1], issuer.MetadataURL())

	if _, err := v.Validate(context.Background(), issuer.Token(issuer.Claims("u", "Seller"))); err != nil {
		t.Fatal(err)
	}
}

func TestInvalidTokensAreRefused(t *testing.T) {
	issuer := authxtest.New(t)
	v := newValidator(t, issuer.URL(), issuer.MetadataURL())
	with := func(key string, value any) jwt.MapClaims {
		claims := issuer.Claims("u", "Seller")
		if value == nil {
			delete(claims, key)
		} else {
			claims[key] = value
		}
		return claims
	}

	tests := map[string]string{
		"a bad signature": authxtest.Sign(t, authxtest.NewKey(t), "key-1", issuer.Claims("u", "Seller")),
		"expired":         issuer.Token(with("exp", time.Now().Add(-time.Hour).Unix())),
		"no expiry":       issuer.Token(with("exp", nil)),
		"another issuer":  issuer.Token(with("iss", "https://elsewhere.example/")),
		"no subject":      issuer.Token(with("sub", nil)),
		"an unknown kid":  authxtest.Sign(t, authxtest.NewKey(t), "never-published", issuer.Claims("u", "Seller")),
		"not a JWT":       "nonsense",
	}
	for name, token := range tests {
		t.Run(name, func(t *testing.T) {
			if _, err := v.Validate(context.Background(), token); !errors.Is(err, authx.ErrInvalidToken) {
				t.Fatalf("got %v, want ErrInvalidToken", err)
			}
		})
	}
}

func TestAnUnknownKidRefreshesTheKeys(t *testing.T) {
	issuer := authxtest.New(t)
	v := newValidator(t, issuer.URL(), issuer.MetadataURL())
	if _, err := v.Validate(context.Background(), issuer.Token(issuer.Claims("u", "Seller"))); err != nil {
		t.Fatal(err)
	}

	issuer.Rotate("key-2")

	if _, err := v.Validate(context.Background(), issuer.Token(issuer.Claims("u", "Seller"))); err != nil {
		t.Fatalf("a token of the rotated key was refused: %v", err)
	}
	// Still unknown after the refresh, and refused at once while another refresh is not yet allowed.
	started := time.Now()
	_, err := v.Validate(context.Background(), authxtest.Sign(t, authxtest.NewKey(t), "key-3", issuer.Claims("u", "Seller")))
	if !errors.Is(err, authx.ErrInvalidToken) || time.Since(started) > 2*time.Second {
		t.Fatalf("got %v after %v", err, time.Since(started))
	}
}

func TestUnreachableKeysAreReportedAndRetried(t *testing.T) {
	issuer := authxtest.New(t)
	token := issuer.Token(issuer.Claims("u", "Seller"))
	unreachable := newValidator(t, issuer.URL(), "http://127.0.0.1:1/.well-known/openid-configuration")

	for range 2 {
		if _, err := unreachable.Validate(context.Background(), token); !errors.Is(err, authx.ErrKeysUnavailable) {
			t.Fatalf("got %v, want ErrKeysUnavailable", err)
		}
	}
}

func TestConfigurationIsRequired(t *testing.T) {
	for _, tt := range [][2]string{{"", "http://x"}, {"http://x", ""}} {
		if _, err := authx.NewValidator(context.Background(), tt[0], tt[1]); err == nil {
			t.Fatalf("accepted %q", tt)
		}
	}
}
