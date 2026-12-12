@service:catalog @UC-006
Feature: List, read and edit my products
  A seller finds their own products, opens one and replaces what they entered at creation (FR-CAT-006, FR-CAT-010,
  FR-ROLE-004). Catalog asks Inventory for stock; in these runs Inventory is a fake that keeps stock in memory with the
  real rules (FEAT-013 D-13). A variant is named by its option values joined with "/", or "default" without options.
  Category 1795 is a leaf with the required list 1001; category 1883 inherits the attributes of category 8322.

  Background:
    Given a loaded category tree
    And a seller whose shop has a pickup address and payout details

  @operation:listMyProducts @FR-CAT-010 @FR-ROLE-004
  Scenario: The list holds only the seller's own products, the most recently updated first (main path)
    Given another seller has 2 products
    And the seller has a product "Áo thun cotton"
    And the seller has a product "Quần jean ống đứng"
    And the seller has a product "Giày thể thao nam"
    When the seller lists their products
    Then the response status is 200
    And the list total is 3
    And the listed titles are "Giày thể thao nam,Quần jean ống đứng,Áo thun cotton"

  @operation:listMyProducts @FR-CAT-010
  Scenario: Each row shows the category, status, price range, available stock and variant count
    Given the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 10    |
      | Xanh | 220000 | 5     |
    And the inventory has 10 on hand and 4 reserved for variant "Đỏ"
    When the seller lists their products
    Then the response status is 200
    And the listed product "Áo thun cotton" has category 1795 with Vietnamese and English names
    And the listed product "Áo thun cotton" is "active" with 2 variants and 11 available
    And the listed product "Áo thun cotton" has the price range 150000 to 220000

  @operation:listMyProducts @FR-CAT-010
  Scenario: Equal prices give a range with the same ends
    Given the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 10    |
      | Xanh | 150000 | 5     |
    When the seller lists their products
    Then the listed product "Áo thun cotton" has the price range 150000 to 150000

  @operation:listMyProducts @FR-CAT-010
  Scenario Outline: Title search ignores case and accents
    Given the seller has a product "Áo thun cotton"
    And the seller has a product "Quần jean ống đứng"
    When the seller lists their products with "q=<query>"
    Then the listed titles are "Áo thun cotton"

    Examples:
      | query   |
      | áo thun |
      | ÁO THUN |
      | ao thun |

  @operation:listMyProducts @FR-CAT-010
  Scenario: The status filter shows one group
    Given the seller has a product "Sản phẩm đang bán"
    And the seller has a product "Sản phẩm ngừng bán"
    And the product is inactive
    And the seller has a product "Sản phẩm hết hàng"
    And the inventory has 3 on hand and 3 reserved for variant "default"
    When the seller lists their products with "status=active"
    Then the listed titles are "Sản phẩm hết hàng,Sản phẩm đang bán"
    When the seller lists their products with "status=inactive"
    Then the listed titles are "Sản phẩm ngừng bán"
    When the seller lists their products with "status=out_of_stock"
    Then the listed titles are "Sản phẩm hết hàng"
    When the seller lists their products with "status=all"
    Then the list total is 3

  @operation:listMyProducts @FR-CAT-010
  Scenario: A product with one variant still in stock is not out of stock
    Given the seller has a product "Hết hàng toàn bộ" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 0     |
      | Xanh | 150000 | 0     |
    And the seller has a product "Còn một phân loại" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 0     |
      | Xanh | 150000 | 2     |
    When the seller lists their products with "status=out_of_stock"
    Then the listed titles are "Hết hàng toàn bộ"

  @operation:listMyProducts @FR-CAT-010
  Scenario: An unsupported status filter is refused
    When the seller lists their products with "status=sold"
    Then the response status is 400
    And the details include "catalog.product_filter_invalid" at "status"

  @operation:listMyProducts @FR-CAT-010
  Scenario: A page that is not a number is refused
    When the seller lists their products with "page=abc"
    Then the response status is 400
    And the error code is "common.validation_failed"
    And the details include "catalog.page_invalid" at "page"

  @operation:listMyProducts @FR-CAT-010
  Scenario: A seller without products gets an empty list
    When the seller lists their products
    Then the response status is 200
    And the list has 0 items
    And the list total is 0

  @operation:listMyProducts @FR-CAT-010
  Scenario: 45 products make three pages of 20
    Given the seller has 45 products
    When the seller lists their products with "page=3"
    Then the list has 5 items
    And the list total is 45

  @operation:getMyProduct @FR-CAT-006 @FR-CAT-007
  Scenario: Opening a product returns everything the editor shows
    Given the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 10    |
      | Xanh | 220000 | 5     |
    And the inventory has 10 on hand and 4 reserved for variant "Đỏ"
    When the seller opens the product
    Then the response status is 200
    And the opened product is "Áo thun cotton" in category 1795, "active", at version 1
    And the opened product has a description, attributes and the option "Màu"
    And the product has the variants "Đỏ,Xanh"
    And the variant "Đỏ" has stock 10 on hand, 4 reserved and 6 available
    And the variant "Đỏ" costs 150000
    And every call to the inventory carried the seller's token

  @operation:updateMyProduct @FR-CAT-006
  Scenario: A seller edits details and a price (main path)
    Given the seller has a product "Áo thun cotton"
    When the seller opens the product
    And the edit field "title" is "\"Áo thun cotton cổ tròn\""
    And the edit field "description" is "\"Vải cotton 100%, thấm hút tốt, đủ size.\""
    And the edit field "attributes" is "[{\"attributeId\":1001,\"valueIds\":[5001],\"texts\":[]}]"
    And the edit sets the price of variant "default" to 175000
    And the seller saves the edit
    Then the response status is 200
    And the opened product is "Áo thun cotton cổ tròn" in category 1795, "active", at version 2
    And the variant "default" costs 175000
    And the inventory received no change
    When the seller lists their products
    Then the listed titles are "Áo thun cotton cổ tròn"
    And the listed product "Áo thun cotton cổ tròn" has the price range 175000 to 175000

  @operation:updateMyProduct @FR-CAT-005
  Scenario: Every broken rule is reported and nothing is saved (1a)
    Given the seller has a product "Áo thun cotton"
    When the seller opens the product
    And the edit field "title" is "\"Short\""
    And the edit sets the price of variant "default" to 0
    And the seller saves the edit
    Then the response status is 400
    And the error code is "common.validation_failed"
    And the details include "catalog.title_too_short" at "title"
    And the details include "catalog.price_out_of_range" at "variants[0].price"
    And the stored product is unchanged
    And the inventory received no change

  @operation:updateMyProduct @FR-CAT-006
  Scenario: Adding an option value keeps the other variants
    Given the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 10    |
      | Xanh | 220000 | 5     |
    When the seller opens the product
    And the edit adds the value "Vàng" to the option "Màu" with price 180000 and stock 5
    And the seller saves the edit
    Then the response status is 200
    And the product has the variants "Đỏ,Xanh,Vàng"
    And the variant "Đỏ" keeps its id
    And the variant "Xanh" keeps its id
    And the variant "Đỏ" costs 150000
    And the variant "Xanh" costs 220000
    And the inventory received one change targeting "Vàng"
    And the variant "Vàng" has stock 5 on hand, 0 reserved and 5 available

  @operation:updateMyProduct @FR-CAT-006
  Scenario: Removing a value without reservations removes its variant
    Given the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 10    |
      | Xanh | 150000 | 5     |
      | Vàng | 150000 | 3     |
    When the seller opens the product
    And the edit removes the value "Vàng" from the option "Màu"
    And the seller saves the edit
    Then the response status is 200
    And the product has the variants "Đỏ,Xanh"
    And the inventory received one change retiring "Vàng"

  @operation:updateMyProduct @FR-CAT-006 @FR-INV-010
  Scenario: A variant with reserved stock cannot be removed (3b)
    Given the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 10    |
      | Vàng | 150000 | 5     |
    And the inventory has 5 on hand and 3 reserved for variant "Vàng"
    When the seller opens the product
    And the edit removes the value "Vàng" from the option "Màu"
    And the seller saves the edit
    Then the response status is 409
    And the error code is "catalog.stock_reserved"
    And the details include "catalog.variant_has_reservations" for the removed variant "Vàng"
    And the message of the reservation detail for variant "Vàng" contains "3"
    And the stored product is unchanged

  @operation:updateMyProduct @FR-CAT-006
  Scenario: Adding an option replaces every variant
    Given the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 10    |
      | Xanh | 150000 | 5     |
    When the seller opens the product
    And the edit adds the option "Size" with values "M,L", each priced 160000 with stock 4
    And the seller saves the edit
    Then the response status is 200
    And the product has the variants "Đỏ/M,Đỏ/L,Xanh/M,Xanh/L"
    And none of the earlier variants remain
    And the inventory received one change retiring "Đỏ,Xanh"
    And the variant "Đỏ/M" has stock 4 on hand, 0 reserved and 4 available

  @operation:updateMyProduct @FR-CAT-006
  Scenario: A kept id cannot change its combination
    Given the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 10    |
      | Xanh | 150000 | 5     |
    When the seller opens the product
    And the edit field "variants[0].optionValues" is "[\"Xanh\"]"
    And the edit field "variants[1].optionValues" is "[\"Đỏ\"]"
    And the seller saves the edit
    Then the response status is 400
    And the details include "catalog.variant_combination_changed" at "variants[0].optionValues"
    And the stored product is unchanged

  @operation:updateMyProduct @FR-CAT-006 @FR-INV-010
  Scenario: Replacing the options is refused while an old variant has reserved stock (3b)
    Given the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 10    |
      | Xanh | 150000 | 5     |
    And the inventory has 5 on hand and 2 reserved for variant "Xanh"
    When the seller opens the product
    And the edit adds the option "Size" with values "M,L", each priced 160000 with stock 4
    And the seller saves the edit
    Then the response status is 409
    And the error code is "catalog.stock_reserved"
    And the details include "catalog.variant_has_reservations" for the removed variant "Xanh"
    And the message of the reservation detail for variant "Xanh" contains "2"
    And the stored product is unchanged
    And the inventory has 10 on hand for variant "Đỏ"
    And the inventory has not retired variant "Đỏ"

  @operation:updateMyProduct @FR-CAT-004 @FR-CAT-006
  Scenario: Moving to another category needs that category's required attributes
    Given category 8322 has the required attribute "1006"
    And the seller has a product "Áo thun cotton"
    When the seller opens the product
    And the edit field "categoryId" is "1883"
    And the edit field "attributes" is "[]"
    And the seller saves the edit
    Then the response status is 400
    And the details include "catalog.attribute_required" at "attributes[1006]"
    When the edit field "attributes" is "[{\"attributeId\":1006,\"valueIds\":[5401],\"texts\":[]}]"
    And the seller saves the edit
    Then the response status is 200

  @operation:updateMyProduct @FR-CAT-006
  Scenario: A save based on an old version is refused (3c)
    Given the seller has a product "Áo thun cotton"
    When the seller opens the product
    And the edit field "title" is "\"Áo thun cotton bản mới\""
    And the seller saves the edit
    Then the response status is 200
    When the edit field "title" is "\"Áo thun cotton bản cũ\""
    And the seller saves the edit with a new key
    Then the response status is 409
    And the error code is "catalog.product_changed"
    And the stored product title is "Áo thun cotton bản mới"

  @operation:updateMyProduct @FR-CAT-006
  Scenario: A repeat of the last applied key returns the current product and changes nothing
    Given the seller has a product "Áo thun cotton"
    When the seller opens the product
    And the edit sets the stock of variant "default" to 40
    And the seller saves the edit
    And the edit field "title" is "\"Một tên khác cho lần gửi lại\""
    And the seller saves the edit with the same key
    Then the response status is 200
    And the opened product is "Áo thun cotton" in category 1795, "active", at version 2
    And the inventory received exactly 1 change

  @operation:updateMyProduct @FR-CAT-006
  Scenario: A missing idempotency key is refused
    Given the seller has a product "Áo thun cotton"
    When the seller opens the product
    And the seller saves the edit without an idempotency key
    Then the response status is 400
    And the details include "catalog.idempotency_key_invalid" at "Idempotency-Key"

  @operation:updateMyProduct @FR-CAT-006
  Scenario: An inactive product can be edited and stays inactive
    Given the seller has a product "Áo thun cotton"
    And the product is inactive
    When the seller opens the product
    And the edit field "title" is "\"Áo thun cotton đã sửa\""
    And the seller saves the edit
    Then the response status is 200
    And the opened product is "Áo thun cotton đã sửa" in category 1795, "inactive", at version 3

  @operation:updateMyProduct @FR-CAT-006
  Scenario: The edit cannot set the status
    Given the seller has a product "Áo thun cotton"
    When the seller opens the product
    And the edit field "status" is "\"inactive\""
    And the seller saves the edit
    Then the response status is 400
    And the details include "common.validation_failed" at "status"

  @operation:updateMyProduct @FR-LOC-004
  Scenario: A missing version is refused
    Given the seller has a product "Áo thun cotton"
    When the seller opens the product
    And the edit has no version
    And the seller saves the edit
    Then the response status is 400
    And the details include "catalog.version_required" at "version"

  @operation:updateMyProduct @FR-INV-010
  Scenario: With Inventory unavailable an edit of details only is saved
    Given the seller has a product "Áo thun cotton"
    And the inventory is unavailable
    When the seller opens the product
    Then the response status is 200
    And the variant "default" has an unknown stock
    When the edit field "title" is "\"Áo thun cotton đã sửa\""
    And the seller saves the edit
    Then the response status is 200
    When the seller lists their products
    Then the response status is 200
    And the listed product "Áo thun cotton đã sửa" has an unknown available stock

  @operation:updateMyProduct @FR-INV-010
  Scenario Outline: With Inventory <failure> an edit that changes stock saves nothing
    Given the seller has a product "Áo thun cotton"
    When the seller opens the product
    And the inventory is <failure>
    And the edit sets the stock of variant "default" to 40
    And the edit field "title" is "\"Áo thun cotton đã sửa\""
    And the seller saves the edit
    Then the response status is 503
    And the error code is "common.dependency_unavailable"
    And the stored product is unchanged

    Examples:
      | failure                  |
      | unavailable              |
      | slower than the deadline |

  @operation:listMyProducts @FR-CAT-010
  Scenario: With Inventory unavailable the out-of-stock filter cannot answer
    Given the seller has a product "Áo thun cotton"
    And the inventory is unavailable
    When the seller lists their products with "status=out_of_stock"
    Then the response status is 503
    And the error code is "common.dependency_unavailable"

  @operation:listMyProducts @FR-ROLE-003
  Scenario: A request without a token is refused (1a)
    When a client lists products without a token
    Then the response status is 401
    And the error code is "common.unauthenticated"

  @operation:getMyProduct @FR-ROLE-004
  Scenario: Another seller cannot open the product (1a)
    Given the seller has a product "Áo thun cotton"
    And the caller is now another seller with a ready shop
    When the seller opens the product
    Then the response status is 404
    And the error code is "common.not_found"

  @operation:updateMyProduct @FR-ROLE-004
  Scenario: Another seller cannot change the product
    Given the seller has a product "Áo thun cotton"
    And the seller opens the product
    And the caller is now another seller with a ready shop
    When the edit field "title" is "\"Tên của người khác đặt\""
    And the edit sets the stock of variant "default" to 40
    And the seller saves the edit
    Then the response status is 404
    And the stored product is unchanged
    And the inventory received no change
    And the inventory has 25 on hand for variant "default"

  @operation:listMyProducts @FR-ROLE-004
  Scenario: Another seller's list and search never show the product
    Given the seller has a product "Áo thun cotton"
    And the caller is now another seller with a ready shop
    When the seller lists their products
    Then the list total is 0
    When the seller lists their products with "q=áo thun"
    Then the list total is 0

  @operation:getMyProduct @FR-ROLE-004
  Scenario Outline: An unknown or malformed product id is not found
    When the seller opens the product id "<id>"
    Then the response status is 404
    And the error code is "common.not_found"

    Examples:
      | id                                   |
      | 0190a000-0000-7000-8000-000000000001 |
      | not-an-id                            |

  @operation:getMyProduct @FR-ROLE-003
  Scenario: A user without the Seller role cannot open a product
    Given the seller has a product "Áo thun cotton"
    And the caller is now a signed-in user without the Seller role
    When the seller opens the product
    Then the response status is 403
    And the error code is "common.forbidden"

  @operation:listMyProducts @FR-ROLE-004
  Scenario: Search text is matched literally
    Given the seller has a product "Giảm giá 50% áo thun"
    And the seller has a product "Quần jean ống đứng"
    When the seller lists their products with "q=50%"
    Then the listed titles are "Giảm giá 50% áo thun"
    When the seller lists their products with "q=' OR 1=1 --"
    Then the response status is 200
    And the list total is 0
