package authx

import (
	"context"
	"errors"
	"log/slog"
	"slices"
	"strings"

	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/metadata"
	"google.golang.org/grpc/status"
)

// RequireRole is a unary interceptor that lets the listed methods (full gRPC names) through only with a valid bearer
// token that carries the role. Other methods pass untouched.
func RequireRole(v *Validator, role string, methods ...string) grpc.UnaryServerInterceptor {
	return func(ctx context.Context, req any, info *grpc.UnaryServerInfo, handler grpc.UnaryHandler) (any, error) {
		if !slices.Contains(methods, info.FullMethod) {
			return handler(ctx, req)
		}
		token, ok := bearer(ctx)
		if !ok {
			return nil, status.Error(codes.Unauthenticated, "a bearer token is required")
		}
		claims, err := v.Validate(ctx, token)
		switch {
		case errors.Is(err, ErrKeysUnavailable):
			slog.ErrorContext(ctx, "cannot validate tokens", "error", err)
			return nil, status.Error(codes.Unavailable, "tokens cannot be validated right now")
		case err != nil:
			slog.WarnContext(ctx, "token refused", "method", info.FullMethod, "error", err)
			return nil, status.Error(codes.Unauthenticated, "the token is not valid")
		case !claims.HasRole(role):
			return nil, status.Errorf(codes.PermissionDenied, "the %s role is required", role)
		}
		return handler(ctx, req)
	}
}

func bearer(ctx context.Context) (string, bool) {
	values := metadata.ValueFromIncomingContext(ctx, "authorization")
	if len(values) != 1 {
		return "", false
	}
	scheme, token, found := strings.Cut(values[0], " ")
	if !found || !strings.EqualFold(scheme, "Bearer") || token == "" {
		return "", false
	}
	return token, true
}
