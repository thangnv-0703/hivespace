"""A shop's own products, newest first (FEAT-011 design §4.2).

Revision ID: 0002
Revises: 0001
"""

from alembic import op

revision = "0002"
down_revision = "0001"
branch_labels = None
depends_on = None


def upgrade() -> None:
    op.execute("CREATE INDEX ix_products_shop ON products (shop_id, created_at DESC, product_id)")


def downgrade() -> None:
    op.execute("DROP INDEX ix_products_shop")
