// Package authx validates Identity's access tokens in a Go service (ADR-0019, dev-standards §6.1 rule 5): ES256 by the
// issuer's discovery document and JWKS, checking issuer and lifetime. Identity issues no audience (FEAT-012 §8). It is
// cross-cutting code only and knows no service concept.
package authx

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
	"slices"
	"strings"
	"sync"
	"time"

	"github.com/MicahParks/keyfunc/v3"
	"github.com/golang-jwt/jwt/v5"
	"golang.org/x/time/rate"
)

const (
	// clockSkew matches the .NET services' default, so a token one service accepts is accepted by the next.
	clockSkew   = 5 * time.Minute
	httpTimeout = 5 * time.Second
	// A token with an unknown key id refreshes the JWKS at most this often.
	unknownKIDRefresh = 10 * time.Second
)

var (
	// ErrInvalidToken is a token that is malformed, expired, from another issuer or not signed by the issuer's keys.
	ErrInvalidToken = errors.New("invalid token")
	// ErrKeysUnavailable means the issuer's keys could not be fetched, so no token can be judged.
	ErrKeysUnavailable = errors.New("signing keys unavailable")
)

// Claims is what a service needs from a valid access token.
type Claims struct {
	Sub   string
	Roles []string
}

// HasRole reports whether the token carries the role.
func (c Claims) HasRole(role string) bool { return slices.Contains(c.Roles, role) }

// Validator checks access tokens of one issuer. The keys are fetched when the first token arrives, so a service can
// start before its issuer is reachable.
type Validator struct {
	ctx         context.Context
	issuer      string
	metadataURL string
	client      *http.Client

	mu   sync.Mutex
	keys keyfunc.Keyfunc
}

// NewValidator builds a validator. ctx ends the background refresh of the keys.
func NewValidator(ctx context.Context, issuer, metadataURL string) (*Validator, error) {
	if issuer == "" || metadataURL == "" {
		return nil, errors.New("authx: the issuer and the metadata URL are required")
	}
	return &Validator{
		ctx:         ctx,
		issuer:      strings.TrimSuffix(issuer, "/"),
		metadataURL: metadataURL,
		client:      &http.Client{Timeout: httpTimeout},
	}, nil
}

// Validate checks the signature, issuer and lifetime and returns the claims.
func (v *Validator) Validate(ctx context.Context, token string) (Claims, error) {
	keys, err := v.keySet(ctx)
	if err != nil {
		return Claims{}, fmt.Errorf("%w: %w", ErrKeysUnavailable, err)
	}

	claims := jwt.MapClaims{}
	if _, err := jwt.ParseWithClaims(token, claims, keys.KeyfuncCtx(ctx),
		jwt.WithValidMethods([]string{jwt.SigningMethodES256.Alg()}),
		jwt.WithExpirationRequired(),
		jwt.WithLeeway(clockSkew),
	); err != nil {
		return Claims{}, fmt.Errorf("%w: %w", ErrInvalidToken, err)
	}

	// Identity writes the issuer with or without a trailing slash depending on how it is configured.
	if issuer, _ := claims.GetIssuer(); strings.TrimSuffix(issuer, "/") != v.issuer {
		return Claims{}, fmt.Errorf("%w: issuer %q is not trusted", ErrInvalidToken, issuer)
	}
	subject, _ := claims.GetSubject()
	if subject == "" {
		return Claims{}, fmt.Errorf("%w: no subject", ErrInvalidToken)
	}
	return Claims{Sub: subject, Roles: roles(claims["role"])}, nil
}

// roles reads the role claim: a string for one role, an array for several.
func roles(claim any) []string {
	switch value := claim.(type) {
	case string:
		return []string{value}
	case []any:
		out := make([]string, 0, len(value))
		for _, item := range value {
			if s, ok := item.(string); ok {
				out = append(out, s)
			}
		}
		return out
	default:
		return nil
	}
}

// keySet returns the cached JWKS, building it on first use. A failure is not cached.
func (v *Validator) keySet(ctx context.Context) (keyfunc.Keyfunc, error) {
	v.mu.Lock()
	defer v.mu.Unlock()
	if v.keys != nil {
		return v.keys, nil
	}

	jwksURL, err := v.discover(ctx)
	if err != nil {
		return nil, err
	}
	mustFetch := false
	keys, err := keyfunc.NewDefaultOverrideCtx(v.ctx, []string{jwksURL}, keyfunc.Override{
		Client:                    v.client,
		HTTPTimeout:               httpTimeout,
		NoErrorReturnFirstHTTPReq: &mustFetch,
		// Fail at once instead of holding a request until the next refresh is allowed.
		RateLimitWaitMax:  time.Millisecond,
		RefreshUnknownKID: rate.NewLimiter(rate.Every(unknownKIDRefresh), 1),
	})
	if err != nil {
		return nil, fmt.Errorf("fetch %s: %w", jwksURL, err)
	}
	v.keys = keys
	return keys, nil
}

func (v *Validator) discover(ctx context.Context) (string, error) {
	request, err := http.NewRequestWithContext(ctx, http.MethodGet, v.metadataURL, nil)
	if err != nil {
		return "", err
	}
	response, err := v.client.Do(request)
	if err != nil {
		return "", fmt.Errorf("discovery: %w", err)
	}
	defer func() { _ = response.Body.Close() }()
	if response.StatusCode != http.StatusOK {
		return "", fmt.Errorf("discovery: status %d", response.StatusCode)
	}
	var metadata struct {
		JWKSURI string `json:"jwks_uri"`
	}
	if err := json.NewDecoder(response.Body).Decode(&metadata); err != nil {
		return "", fmt.Errorf("discovery: %w", err)
	}
	if metadata.JWKSURI == "" {
		return "", errors.New("discovery: no jwks_uri")
	}
	return metadata.JWKSURI, nil
}
