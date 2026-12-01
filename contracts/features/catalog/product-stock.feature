@service:catalog @operation:setMyProductStock @UC-006
Feature: Set the stock of my product's variants
  A seller sets new on-hand totals through Catalog, which asks Inventory to apply them all or none; a total below the
  reserved quantity is refused (FR-CAT-007, FR-INV-010). Inventory is a fake with the real rules in these runs (D-13).

  Background:
    Given a loaded category tree
    And a seller whose shop has a pickup address and payout details
    And the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 10    |
      | Xanh | 150000 | 5     |

  @FR-CAT-007
  Scenario: Setting a new total (main path)
    When the seller sets the stock of variant "Đỏ" to "40"
    Then the response status is 200
    And the variant "Đỏ" has stock 40 on hand, 0 reserved and 40 available
    And the inventory has 40 on hand for variant "Đỏ"
    And the inventory has 5 on hand for variant "Xanh"
    And the stored product is unchanged
    And every call to the inventory carried the seller's token

  @FR-INV-010
  Scenario: A total below the reserved quantity is refused (3a)
    Given the inventory has 10 on hand and 4 reserved for variant "Đỏ"
    When the seller sets the stock of variant "Đỏ" to "3" in "en"
    Then the response status is 409
    And the error code is "catalog.stock_reserved"
    And the details are exactly "catalog.stock_below_reserved" at "variants[0].onHand"
    And the message of the detail at "variants[0].onHand" contains "4"
    And the inventory has 10 on hand for variant "Đỏ"

  @FR-INV-001 @FR-INV-010
  Scenario: A total equal to the reserved quantity leaves nothing available
    Given the inventory has 10 on hand and 4 reserved for variant "Đỏ"
    When the seller sets the stock of variant "Đỏ" to "4"
    Then the response status is 200
    And the variant "Đỏ" has stock 4 on hand, 4 reserved and 0 available

  @FR-INV-010
  Scenario: Several variants change together or not at all
    Given the inventory has 5 on hand and 2 reserved for variant "Xanh"
    When the seller sets the stock:
      | variant | onHand |
      | Đỏ      | 20     |
      | Xanh    | 1      |
    Then the response status is 409
    And the details include "catalog.stock_below_reserved" at "variants[1].onHand"
    And the inventory has 10 on hand for variant "Đỏ"
    And the inventory has 5 on hand for variant "Xanh"
    When the seller sets the stock:
      | variant | onHand |
      | Đỏ      | 20     |
      | Xanh    | 30     |
    Then the response status is 200
    And the inventory has 20 on hand for variant "Đỏ"
    And the inventory has 30 on hand for variant "Xanh"

  @FR-CAT-007
  Scenario Outline: A total outside 0 to 999,999 is refused with the limit
    When the seller sets the stock of variant "Đỏ" to "<total>" in "en"
    Then the response status is 400
    And the details include "catalog.stock_invalid" at "variants[0].onHand"
    And the message of the detail at "variants[0].onHand" contains "999,999"
    And the inventory received no change

    Examples:
      | total   |
      | -1      |
      | 1000000 |
      | 2.5     |

  @FR-CAT-007
  Scenario: A variant of another product is refused
    When the seller sets the stock of an unknown variant to 5
    Then the response status is 400
    And the details include "catalog.variant_not_found" at "variants[0].variantId"

  @FR-CAT-007
  Scenario: An empty list is refused
    When the seller sends an empty stock list
    Then the response status is 400
    And the details include "catalog.stock_variants_required" at "variants"

  @FR-CAT-007
  Scenario: An inactive product can be restocked
    Given the product is inactive
    When the seller sets the stock of variant "Đỏ" to "12"
    Then the response status is 200
    And the inventory has 12 on hand for variant "Đỏ"

  @FR-INV-010
  Scenario: With Inventory unavailable nothing is set
    Given the inventory is unavailable
    When the seller sets the stock of variant "Đỏ" to "40"
    Then the response status is 503
    And the error code is "common.dependency_unavailable"

  @FR-ROLE-004
  Scenario: Another seller cannot set the stock (1a)
    Given the caller is now another seller with a ready shop
    When the seller sets the stock of variant "Đỏ" to "40"
    Then the response status is 404
    And the inventory received no change

  @FR-ROLE-003
  Scenario: A user without the Seller role cannot set the stock
    Given the caller is now a signed-in user without the Seller role
    When the seller sets the stock of variant "Đỏ" to "40"
    Then the response status is 403
    And the inventory received no change
