@service:catalog @operation:createProduct @UC-005
Feature: Create a product with variants and stock
  A seller lists a product in their own shop: a leaf category, title, description, the category's attributes and one
  variant per option combination, each with a price in dong and an initial stock (FR-CAT-001, FR-CAT-002, FR-CAT-004,
  FR-CAT-005, FR-CAT-020, FR-CAT-022, FR-CAT-023, FR-SHOP-011, FR-ROLE-003, FR-ROLE-004).
  Category 1795 (Smartphones) is a leaf with the required single list 1001 (Brand) and the optional multiple list 1003
  (Color, at most 3); category 1789 is not a leaf.

  Background:
    Given a loaded category tree
    And a valid product in category 1795

  @FR-CAT-001 @FR-CAT-002 @FR-CAT-004
  Scenario: A seller with a ready shop creates a product with one variant (main path)
    Given a seller whose shop has a pickup address and payout details
    When the seller creates the product
    Then the response status is 201
    And the product is created as active with 1 variant and total stock 25
    And the product belongs to the seller's shop

  @FR-CAT-002
  Scenario: Two options give one variant per combination
    Given a seller whose shop has a pickup address and payout details
    And the product has the options:
      | name | values    |
      | Màu  | Đỏ,Xanh   |
      | Size | M,L,XL    |
    When the seller creates the product
    Then the response status is 201
    And the product is created as active with 6 variants and total stock 60

  @FR-CAT-002
  Scenario: A variant with no stock is accepted
    Given a seller whose shop has a pickup address and payout details
    And the product field "variants[0].stock" is "0"
    When the seller creates the product
    Then the response status is 201
    And the product is created as active with 1 variant and total stock 0

  @FR-CAT-001
  Scenario: Titles need not be unique
    Given a seller whose shop has a pickup address and payout details
    And the product title is "Áo thun cotton cổ tròn"
    When the seller creates the product
    And the seller creates the product
    Then the response status is 201
    And the seller's shop has 2 products

  @FR-CAT-001
  Scenario: A category that is not a leaf is refused
    Given a seller whose shop has a pickup address and payout details
    And the product field "categoryId" is "1789"
    When the seller creates the product
    Then the response status is 400
    And the error code is "common.validation_failed"
    And the details include "catalog.category_not_leaf" at "categoryId"
    And no product exists

  @FR-CAT-001
  Scenario: An unknown category is refused
    Given a seller whose shop has a pickup address and payout details
    And the product field "categoryId" is "999999"
    When the seller creates the product
    Then the response status is 400
    And the details include "catalog.category_not_found" at "categoryId"

  @FR-CAT-004
  Scenario: A missing required attribute is named
    Given a seller whose shop has a pickup address and payout details
    And the product has no attribute "1001"
    When the seller creates the product
    Then the response status is 400
    And the details include "catalog.attribute_required" at "attributes[1001]"
    And no product exists

  @FR-CAT-023
  Scenario: A leaf without attributes of its own uses its nearest ancestor's
    Given a seller whose shop has a pickup address and payout details
    And category 8322 has the required attribute "1006"
    And the product field "categoryId" is "1883"
    And the product has no attribute "1001"
    When the seller creates the product
    Then the response status is 400
    And the details include "catalog.attribute_required" at "attributes[1006]"
    When the product attribute "1006" has the values "5401"
    And the seller creates the product
    Then the response status is 201

  @FR-CAT-020
  Scenario: More values than a multiple list allows are refused with its maximum
    Given a seller whose shop has a pickup address and payout details
    And the product attribute "1003" has the values "5201,5202,5203,5204"
    When the seller creates the product in "en"
    Then the response status is 400
    And the details include "catalog.attribute_too_many_values" at "attributes[1003]"
    And the message of the detail at "attributes[1003]" contains "3"

  @FR-CAT-020
  Scenario: A value from another attribute's list is refused
    Given a seller whose shop has a pickup address and payout details
    And the product attribute "1001" has the values "5101"
    When the seller creates the product
    Then the response status is 400
    And the details include "catalog.attribute_value_invalid" at "attributes[1001]"

  @FR-CAT-022
  Scenario: Typed text on a list that does not accept other values is refused
    Given a seller whose shop has a pickup address and payout details
    And the product attribute "1001" has the text "Hãng Nhỏ ABC"
    When the seller creates the product
    Then the response status is 400
    And the details include "catalog.attribute_value_invalid" at "attributes[1001]"

  @FR-CAT-022
  Scenario: Typed text on a list that accepts other values is accepted
    Given a seller whose shop has a pickup address and payout details
    And the attribute "1001" accepts other values
    And the product attribute "1001" has the text "Hãng Nhỏ ABC"
    When the seller creates the product
    Then the response status is 201

  @FR-CAT-005
  Scenario: Every invalid value is reported at its own field in one response
    Given a seller whose shop has a pickup address and payout details
    And the product title is "Short"
    And the product field "variants[0].price.amount" is "0"
    And the product field "variants[0].stock" is "-1"
    When the seller creates the product
    Then the response status is 400
    And the details include "catalog.title_too_short" at "title"
    And the details include "catalog.price_out_of_range" at "variants[0].price"
    And the details include "catalog.stock_invalid" at "variants[0].stock"
    And no product exists

  @FR-CAT-005 @FR-CUR-003
  Scenario: A price that is not whole dong is refused with the other errors
    Given a seller whose shop has a pickup address and payout details
    And the product field "variants[0].price.amount" is "1500.5"
    And the product title is "Short"
    When the seller creates the product
    Then the response status is 400
    And the details include "catalog.price_not_whole" at "variants[0].price"
    And the details include "catalog.title_too_short" at "title"

  @FR-CAT-005
  Scenario: Option values equal ignoring case are a duplicate combination
    Given a seller whose shop has a pickup address and payout details
    And the product has the options:
      | name | values |
      | Màu  | Đỏ,đỏ  |
    When the seller creates the product
    Then the response status is 400
    And the details include "catalog.variant_duplicate" at "options[0].values[1]"

  @FR-CAT-005
  Scenario: More than 50 combinations are refused with the limit
    Given a seller whose shop has a pickup address and payout details
    And the product has the options:
      | name | values                  |
      | Màu  | A1,A2,A3,A4,A5,A6,A7,A8 |
      | Size | B1,B2,B3,B4,B5,B6,B7    |
    When the seller creates the product in "en"
    Then the response status is 400
    And the details include "catalog.too_many_variants" at "variants"
    And the message of the detail at "variants" contains "50"

  @FR-CAT-002
  Scenario: A variant list that leaves out a combination is refused
    Given a seller whose shop has a pickup address and payout details
    And the product has the options:
      | name | values  |
      | Màu  | Đỏ,Xanh |
      | Size | M,L,XL  |
    And the variant list leaves out its last combination
    When the seller creates the product
    Then the response status is 400
    And the details include "catalog.variant_grid_mismatch" at "variants"

  @FR-CAT-002
  Scenario: A variant list that repeats a combination is refused
    Given a seller whose shop has a pickup address and payout details
    And the product has the options:
      | name | values  |
      | Màu  | Đỏ,Xanh |
    And the variant list repeats its first combination
    When the seller creates the product
    Then the response status is 400
    And the details include "catalog.variant_grid_mismatch" at "variants"

  @FR-CAT-005
  Scenario: Three options are refused with the limit of 2
    Given a seller whose shop has a pickup address and payout details
    And the product has the options:
      | name      | values |
      | Màu       | Đỏ     |
      | Size      | M      |
      | Chất liệu | Cotton |
    When the seller creates the product in "en"
    Then the response status is 400
    And the details include "catalog.too_many_options" at "options"
    And the message of the detail at "options" contains "2"

  @FR-CAT-005 @FR-LOC-004
  Scenario: Messages follow the seller's language with the same codes
    Given a seller whose shop has a pickup address and payout details
    And the product title is "Short"
    When the seller creates the product in "en"
    Then the response status is 400
    And the message of the detail at "title" is "The product name needs at least 10 characters."
    When the seller creates the product in "vi"
    Then the response status is 400
    And the message of the detail at "title" is "Tên sản phẩm cần ít nhất 10 ký tự."

  @FR-SHOP-011
  Scenario: A shop without a pickup address is not ready
    Given a seller whose shop has payout details but no pickup address
    When the seller creates the product
    Then the response status is 409
    And the error code is "catalog.shop_not_ready"
    And the details are exactly "catalog.shop_pickup_address_missing" at "shop.pickupAddress"
    And no product exists

  @FR-SHOP-011
  Scenario: A shop without payout details is not ready
    Given a seller whose shop has a pickup address but no payout details
    When the seller creates the product
    Then the response status is 409
    And the error code is "catalog.shop_not_ready"
    And the details are exactly "catalog.shop_payout_missing" at "shop.payout"

  @FR-SHOP-011
  Scenario: A shop missing both parts names both
    Given a seller whose shop has neither a pickup address nor payout details
    When the seller creates the product
    Then the response status is 409
    And the details include "catalog.shop_pickup_address_missing" at "shop.pickupAddress"
    And the details include "catalog.shop_payout_missing" at "shop.payout"

  @FR-SHOP-011
  Scenario: A seller whose shop the catalog has not heard of yet is told both parts are missing
    Given a seller whose shop the catalog does not know yet
    When the seller creates the product
    Then the response status is 409
    And the details include "catalog.shop_pickup_address_missing" at "shop.pickupAddress"
    And the details include "catalog.shop_payout_missing" at "shop.payout"

  @FR-ROLE-003
  Scenario: A request without a token is refused
    When a client creates the product without a token
    Then the response status is 401
    And the error code is "common.unauthenticated"

  @FR-ROLE-003
  Scenario: An expired token is refused
    Given a seller whose shop has a pickup address and payout details
    When the seller creates the product with an expired token
    Then the response status is 401
    And the error code is "common.unauthenticated"

  @FR-ROLE-003
  Scenario: A token signed by another key is refused
    Given a seller whose shop has a pickup address and payout details
    When the seller creates the product with a token signed by another key
    Then the response status is 401
    And the error code is "common.unauthenticated"

  @FR-ROLE-003
  Scenario: A user without the Seller role is not allowed
    Given a signed-in user without the Seller role
    When the seller creates the product
    Then the response status is 403
    And the error code is "common.forbidden"
    And no product exists

  @FR-ROLE-004
  Scenario: The body cannot name a shop
    Given a seller whose shop has a pickup address and payout details
    And the product field "shopId" is "\"0190a000-0000-7000-8000-000000000001\""
    When the seller creates the product
    Then the response status is 400
    And the details include "common.validation_failed" at "shopId"
    And no product exists

  @FR-CAT-001
  Scenario: A repeat with the same key returns the first result and creates nothing
    Given a seller whose shop has a pickup address and payout details
    When the seller creates the product
    And the product title is "Một tên khác cho lần gửi lại"
    And the seller creates the product again with the same key
    Then the response status is 201
    And the response is the first product
    And the seller's shop has 1 product

  @FR-CAT-001
  Scenario: A missing idempotency key is refused
    Given a seller whose shop has a pickup address and payout details
    When the seller creates the product without an idempotency key
    Then the response status is 400
    And the details include "catalog.idempotency_key_invalid" at "Idempotency-Key"
