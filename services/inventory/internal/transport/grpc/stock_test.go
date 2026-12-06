package grpc_test

import (
	"context"
	"errors"
	"net"
	"testing"
	"time"

	"google.golang.org/genproto/googleapis/rpc/errdetails"
	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/credentials/insecure"
	"google.golang.org/grpc/metadata"
	"google.golang.org/grpc/status"
	"google.golang.org/grpc/test/bufconn"

	"hivespace.dev/libs/go/authx"
	"hivespace.dev/libs/go/authx/authxtest"
	inventoryv1 "hivespace.dev/libs/go/gen/hivespace/inventory/v1"
	"hivespace.dev/services/inventory/internal/app"
	"hivespace.dev/services/inventory/internal/domain"
	transport "hivespace.dev/services/inventory/internal/transport/grpc"
)

const (
	variant  = "01930000-0000-7000-8000-000000000001"
	changeID = "01930000-0000-7000-8000-000000000002"
)

// fakeStore serves one variant with 10 on hand and 4 reserved and plans against it, writing nothing.
type fakeStore struct {
	app.Store
	fail error
}

func (f fakeStore) GetStocks(context.Context, []string) ([]domain.Stock, error) {
	return []domain.Stock{{VariantID: variant, OnHand: 10, Reserved: 4}}, f.fail
}

func (f fakeStore) ApplyStockChanges(ctx context.Context, c app.Change, plan app.Planner) ([]domain.Stock, []domain.Conflict, error) {
	items, err := f.GetStocks(ctx, nil)
	if err != nil {
		return nil, nil, err
	}
	_, conflicts, err := plan(map[string]domain.Stock{variant: items[0]})
	if err != nil || len(conflicts) > 0 {
		return nil, conflicts, err
	}
	return items, nil, nil
}

type harness struct {
	client inventoryv1.InventoryServiceClient
	issuer *authxtest.Issuer
}

// start runs the server as cmd/inventory wires it: the real interceptor over an in-memory connection.
func start(t *testing.T, store app.Store) harness {
	t.Helper()
	issuer := authxtest.New(t)
	validator, err := authx.NewValidator(t.Context(), issuer.URL(), issuer.MetadataURL())
	if err != nil {
		t.Fatal(err)
	}
	server := grpc.NewServer(grpc.UnaryInterceptor(authx.RequireRole(validator, "Seller", transport.SellerMethods...)))
	inventoryv1.RegisterInventoryServiceServer(server, transport.Server{App: app.New(store)})
	listener := bufconn.Listen(1 << 20)
	go func() { _ = server.Serve(listener) }()
	t.Cleanup(server.Stop)

	conn, err := grpc.NewClient("passthrough:///bufnet",
		grpc.WithContextDialer(func(context.Context, string) (net.Conn, error) { return listener.Dial() }),
		grpc.WithTransportCredentials(insecure.NewCredentials()))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = conn.Close() })
	return harness{client: inventoryv1.NewInventoryServiceClient(conn), issuer: issuer}
}

func withToken(token string) context.Context {
	return metadata.AppendToOutgoingContext(context.Background(), "authorization", "Bearer "+token)
}

func (h harness) seller() context.Context {
	return withToken(h.issuer.Token(h.issuer.Claims("seller-1", []string{"Buyer", "Seller"})))
}

// calls are the two seller methods.
func (h harness) calls() map[string]func(context.Context) error {
	return map[string]func(context.Context) error{
		"GetStock": func(ctx context.Context) error {
			_, err := h.client.GetStock(ctx, &inventoryv1.GetStockRequest{VariantIds: []string{variant}})
			return err
		},
		"ApplyStockChanges": func(ctx context.Context) error {
			_, err := h.client.ApplyStockChanges(ctx, &inventoryv1.ApplyStockChangesRequest{
				ChangeId: changeID, Targets: []*inventoryv1.StockTarget{{VariantId: variant, OnHand: 12}},
			})
			return err
		},
	}
}

func TestTac0136SellerMethodsNeedASellerToken(t *testing.T) {
	h := start(t, fakeStore{})
	expired := h.issuer.Claims("u", "Seller")
	expired["exp"] = time.Now().Add(-time.Hour).Unix()

	tests := []struct {
		name string
		ctx  context.Context
		want codes.Code
	}{
		{"no token", context.Background(), codes.Unauthenticated},
		{"a bad signature", withToken(authxtest.Sign(t, authxtest.NewKey(t), "key-1", h.issuer.Claims("u", "Seller"))), codes.Unauthenticated},
		{"an expired token", withToken(h.issuer.Token(expired)), codes.Unauthenticated},
		{"no Seller role", withToken(h.issuer.Token(h.issuer.Claims("u", "Buyer"))), codes.PermissionDenied},
		{"a seller", h.seller(), codes.OK},
	}
	for _, tt := range tests {
		for name, call := range h.calls() {
			t.Run(tt.name+" on "+name, func(t *testing.T) {
				if got := status.Code(call(tt.ctx)); got != tt.want {
					t.Fatalf("got %s, want %s", got, tt.want)
				}
			})
		}
	}
}

func TestTac0136GetAvailabilityStaysAnonymous(t *testing.T) {
	h := start(t, fakeStore{})

	if _, err := h.client.GetAvailability(context.Background(), &inventoryv1.GetAvailabilityRequest{VariantIds: []string{variant}}); err != nil {
		t.Fatal(err)
	}
}

func TestGetStockReturnsTheQuantities(t *testing.T) {
	h := start(t, fakeStore{})

	response, err := h.client.GetStock(h.seller(), &inventoryv1.GetStockRequest{VariantIds: []string{variant}})
	if err != nil {
		t.Fatal(err)
	}
	item := response.GetItems()[0]
	if item.GetVariantId() != variant || item.GetOnHand() != 10 || item.GetReserved() != 4 || item.GetAvailable() != 6 || item.GetRetired() {
		t.Fatalf("got %v", item)
	}
}

func TestAConflictIsAFailedPreconditionWithTheReservedQuantity(t *testing.T) {
	h := start(t, fakeStore{})

	_, err := h.client.ApplyStockChanges(h.seller(), &inventoryv1.ApplyStockChangesRequest{
		ChangeId: changeID, Targets: []*inventoryv1.StockTarget{{VariantId: variant, OnHand: 3}},
	})

	st := status.Convert(err)
	if st.Code() != codes.FailedPrecondition {
		t.Fatalf("got %v", err)
	}
	var reason string
	var violation *errdetails.PreconditionFailure_Violation
	for _, d := range st.Details() {
		switch detail := d.(type) {
		case *errdetails.ErrorInfo:
			reason = detail.GetReason()
		case *errdetails.PreconditionFailure:
			violation = detail.GetViolations()[0]
		}
	}
	if reason != "inventory.stock_conflict" || violation.GetType() != "BELOW_RESERVED" ||
		violation.GetSubject() != variant || violation.GetDescription() != "4" {
		t.Fatalf("reason %q, violation %v", reason, violation)
	}
}

func TestInvalidRequestsAndFailuresAreMapped(t *testing.T) {
	tests := []struct {
		name  string
		store app.Store
		req   *inventoryv1.ApplyStockChangesRequest
		want  codes.Code
	}{
		{"a bad id", fakeStore{}, &inventoryv1.ApplyStockChangesRequest{ChangeId: "x", RetireVariantIds: []string{variant}}, codes.InvalidArgument},
		{"an empty change", fakeStore{}, &inventoryv1.ApplyStockChangesRequest{ChangeId: changeID}, codes.InvalidArgument},
		{"on hand out of range", fakeStore{}, &inventoryv1.ApplyStockChangesRequest{
			ChangeId: changeID, Targets: []*inventoryv1.StockTarget{{VariantId: variant, OnHand: -1}},
		}, codes.InvalidArgument},
		{"set and retired", fakeStore{}, &inventoryv1.ApplyStockChangesRequest{
			ChangeId: changeID, Targets: []*inventoryv1.StockTarget{{VariantId: variant, OnHand: 1}}, RetireVariantIds: []string{variant},
		}, codes.InvalidArgument},
		{"a database failure", fakeStore{fail: errors.New("boom")},
			&inventoryv1.ApplyStockChangesRequest{ChangeId: changeID, RetireVariantIds: []string{variant}}, codes.Internal},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			h := start(t, tt.store)
			_, err := h.client.ApplyStockChanges(h.seller(), tt.req)
			if got := status.Code(err); got != tt.want {
				t.Fatalf("got %s (%v), want %s", got, err, tt.want)
			}
		})
	}
}
