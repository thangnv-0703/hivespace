"""The product read model (FEAT-018 design §4.1). Every table is a projection of data another service owns.

Revision ID: 0001
Revises:
"""

from alembic import op

revision = "0001"
down_revision = None
branch_labels = None
depends_on = None

UP = [
    "CREATE EXTENSION IF NOT EXISTS unaccent",
    # An immutable wrapper, so the expression can be used in a stored column (unaccent() itself is STABLE).
    """
    CREATE FUNCTION search_fold(text) RETURNS text
      LANGUAGE sql IMMUTABLE PARALLEL SAFE
      AS $$ SELECT public.unaccent('public.unaccent'::regdictionary, lower($1)) $$
    """,
    """
    CREATE TABLE inbox (
      event_id uuid NOT NULL, consumer varchar(200) NOT NULL, processed_at timestamptz NOT NULL,
      PRIMARY KEY (event_id, consumer))
    """,
    """
    CREATE TABLE categories (
      id         integer PRIMARY KEY,
      parent_id  integer NULL,
      name_vi    text NOT NULL,
      name_en    text NOT NULL,
      position   integer NOT NULL,
      image_url  text NULL,
      path       integer[] NOT NULL
    )
    """,
    "CREATE INDEX ix_categories_parent ON categories (parent_id, position)",
    "CREATE TABLE shops (shop_id uuid PRIMARY KEY, name text NOT NULL, version integer NOT NULL)",
    """
    CREATE TABLE products (
      product_id     uuid PRIMARY KEY,
      shop_id        uuid NOT NULL,
      category_id    integer NOT NULL,
      category_path  integer[] NOT NULL DEFAULT '{}',
      title          text NOT NULL,
      description    text NOT NULL,
      prices         bigint[] NOT NULL,
      min_price      bigint NOT NULL,
      max_price      bigint NOT NULL,
      currency       char(3) NOT NULL,
      created_at     timestamptz NOT NULL,
      version        integer NOT NULL,
      document       tsvector GENERATED ALWAYS AS (
                       setweight(to_tsvector('simple', search_fold(title)), 'A') ||
                       setweight(to_tsvector('simple', search_fold(description)), 'B')) STORED
    )
    """,
    "CREATE INDEX ix_products_document ON products USING gin (document)",
    "CREATE INDEX ix_products_category_path ON products USING gin (category_path)",
    "CREATE INDEX ix_products_created ON products (created_at DESC, product_id)",
    "CREATE INDEX ix_products_min_price ON products (min_price, product_id)",
    "CREATE INDEX ix_products_max_price ON products (max_price DESC, product_id)",
    "CREATE TABLE product_versions (product_id uuid PRIMARY KEY, version integer NOT NULL)",
    "CREATE TABLE product_variants (variant_id uuid PRIMARY KEY, product_id uuid NOT NULL)",
    "CREATE INDEX ix_product_variants_product ON product_variants (product_id)",
    """
    CREATE TABLE variant_stock (
      variant_id uuid PRIMARY KEY, available bigint NOT NULL, version bigint NOT NULL)
    """,
]

DOWN = [
    "DROP TABLE variant_stock",
    "DROP TABLE product_variants",
    "DROP TABLE product_versions",
    "DROP TABLE products",
    "DROP TABLE shops",
    "DROP TABLE categories",
    "DROP TABLE inbox",
    "DROP FUNCTION search_fold(text)",
    "DROP EXTENSION IF EXISTS unaccent",
]


def upgrade() -> None:
    for statement in UP:
        op.execute(statement)


def downgrade() -> None:
    for statement in DOWN:
        op.execute(statement)
