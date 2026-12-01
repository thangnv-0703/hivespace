package grpc

import (
	"context"
	"errors"
	"log/slog"
	"strconv"

	"google.golang.org/genproto/googleapis/rpc/errdetails"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/protoadapt"

	inventoryv1 "hivespace.dev/libs/go/gen/hivespace/inventory/v1"
	"hivespace.dev/services/inventory/internal/app"
	"hivespace.dev/services/inventory/internal/domain"
)

// The error domain and reasons of google.rpc.ErrorInfo (dev-standards §6.1 rule 4, design §3.7).
const (
	errorDomain           = "inventory"
	reasonStockConflict   = "inventory.stock_conflict"
	reasonInvalidArgument = "inventory.invalid_argument"
)

// SellerMethods are the RPCs that need a bearer token with the Seller role (FEAT-013 D-9).
var SellerMethods = []string{
	inventoryv1.InventoryService_GetStock_FullMethodName,
	inventoryv1.InventoryService_ApplyStockChanges_FullMethodName,
}

// GetStock returns the stock of the asked variants; variants without stock are omitted.
func (s Server) GetStock(ctx context.Context, req *inventoryv1.GetStockRequest) (*inventoryv1.GetStockResponse, error) {
	items, err := s.App.GetStock(ctx, req.GetVariantIds())
	if err != nil {
		return nil, toStatus(ctx, err)
	}
	return &inventoryv1.GetStockResponse{Items: toVariantStock(items)}, nil
}

// ApplyStockChanges sets on-hand totals and retires variants, all or nothing.
func (s Server) ApplyStockChanges(ctx context.Context, req *inventoryv1.ApplyStockChangesRequest) (*inventoryv1.ApplyStockChangesResponse, error) {
	change := app.Change{ID: req.GetChangeId(), Retire: req.GetRetireVariantIds(), Reference: req.GetReference()}
	for _, t := range req.GetTargets() {
		change.Targets = append(change.Targets, domain.Target{VariantID: t.GetVariantId(), OnHand: t.GetOnHand()})
	}
	items, err := s.App.ApplyStockChanges(ctx, change)
	if err != nil {
		return nil, toStatus(ctx, err)
	}
	return &inventoryv1.ApplyStockChangesResponse{Items: toVariantStock(items)}, nil
}

func toVariantStock(items []domain.Stock) []*inventoryv1.VariantStock {
	out := make([]*inventoryv1.VariantStock, 0, len(items))
	for _, s := range items {
		out = append(out, &inventoryv1.VariantStock{
			VariantId: s.VariantID, OnHand: s.OnHand, Reserved: s.Reserved, Available: s.Available(), Retired: s.Retired,
		})
	}
	return out
}

func toStatus(ctx context.Context, err error) error {
	var conflict *app.ConflictError
	switch {
	case errors.As(err, &conflict):
		failure := &errdetails.PreconditionFailure{}
		for _, c := range conflict.Conflicts {
			failure.Violations = append(failure.Violations, &errdetails.PreconditionFailure_Violation{
				Type: string(c.Kind), Subject: c.VariantID, Description: strconv.FormatInt(c.Reserved, 10),
			})
		}
		return withDetails(codes.FailedPrecondition, conflict.Error(), errorInfo(reasonStockConflict), failure)
	case errors.Is(err, app.ErrInvalidArgument), errors.Is(err, domain.ErrInvalidStock):
		return withDetails(codes.InvalidArgument, err.Error(), errorInfo(reasonInvalidArgument))
	case errors.Is(err, context.Canceled), errors.Is(err, context.DeadlineExceeded):
		return status.FromContextError(err).Err()
	default:
		slog.ErrorContext(ctx, "stock call failed", "error", err)
		return status.Error(codes.Internal, "internal error")
	}
}

func errorInfo(reason string) *errdetails.ErrorInfo {
	return &errdetails.ErrorInfo{Reason: reason, Domain: errorDomain}
}

func withDetails(code codes.Code, message string, details ...protoadapt.MessageV1) error {
	st := status.New(code, message)
	detailed, err := st.WithDetails(details...)
	if err != nil {
		return st.Err()
	}
	return detailed.Err()
}
