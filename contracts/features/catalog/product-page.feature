@service:catalog @UC-009
Feature: Public product page
  Any visitor reads a product on sale and its live availability without signing in (FR-CAT-012, FR-CAT-013, FR-CAT-014,
  FR-CAT-015). Inventory owns stock; the details show even when it cannot be asked.

  Background:
    Given a loaded category tree
    And a seller whose shop has a pickup address and payout details

  @operation:getProduct @FR-CAT-012 @FR-CAT-015 @FR-LOC-007
  Scenario: A visitor reads the details without a token (AC-015-1.1, 1.3, 1.4, 1.5)
    Given the seller has a product "Áo thun cotton cổ tròn"
    When a visitor opens the product page
    Then the response status is 200
    And the page shows the title "Áo thun cotton cổ tròn", the seller type "individual" and a return window of 7 days
    And the page's category, attribute names and values have Vietnamese and English text
    And the page's shop has only an id, a name and a seller type

  @operation:getProduct @FR-CAT-012
  Scenario: The description is returned as the seller wrote it (AC-015-1.2)
    Given the seller has a product described as:
      """
      Dòng thứ nhất của mô tả.
      <b>giảm giá</b> ở dòng thứ hai.
      """
    When a visitor opens the product page
    Then the response status is 200
    And the page's description is exactly what the seller wrote

  @operation:getProductAvailability @FR-CAT-014
  Scenario: Availability publishes the quantity only when it is low
    Given the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 11    |
      | Xanh | 160000 | 10    |
      | Đen  | 170000 | 0     |
    When a visitor asks for the product's availability
    Then the response status is 200
    And the availability of variant "Đỏ" is "in_stock" with no quantity
    And the availability of variant "Xanh" is "low_stock" with 10 remaining
    And the availability of variant "Đen" is "sold_out" with no quantity

  @operation:getProductAvailability @FR-CAT-014
  Scenario: An unavailable inventory fails only the availability (AC-015-2.11)
    Given the seller has a product "Áo thun cotton cổ tròn"
    And the inventory is unavailable
    When a visitor asks for the product's availability
    Then the response status is 503
    And the error code is "common.dependency_unavailable"
    When a visitor opens the product page
    Then the response status is 200

  @operation:getProductAvailability @FR-CAT-014
  Scenario: A slow inventory is given up on (AC-015-2.11)
    Given the seller has a product "Áo thun cotton cổ tròn"
    And the inventory is slower than the deadline
    When a visitor asks for the product's availability
    Then the response status is 503
    And the error code is "common.dependency_unavailable"

  @operation:getProduct @operation:getProductAvailability @FR-CAT-013
  Scenario: A removed variant is in neither response (AC-015-2.12)
    Given the seller has a product "Áo thun cotton" with variants:
      | Màu  | price  | stock |
      | Đỏ   | 150000 | 5     |
      | Xanh | 160000 | 5     |
    And the seller opens the product
    And the edit removes the value "Xanh" from the option "Màu"
    And the seller saves the edit
    When a visitor opens the product page
    Then the page does not mention variant "Xanh"
    When a visitor asks for the product's availability
    Then the page does not mention variant "Xanh"

  @operation:getProduct @operation:getProductAvailability @FR-CAT-008
  Scenario: An inactive product is not found, also for its seller (AC-015-3.1)
    Given the seller has a product "Áo thun cotton cổ tròn"
    And the product is inactive
    When a visitor opens the product page
    Then the response status is 404
    And the error code is "common.not_found"
    When the seller opens the product page with their token
    Then the response status is 404
    When a visitor asks for the product's availability
    Then the response status is 404
    And the error code is "common.not_found"

  @operation:getProduct @operation:getProductAvailability
  Scenario Outline: Unknown and malformed ids are not found (AC-015-3.2)
    When a visitor opens the product page of "<id>"
    Then the response status is 404
    And the error code is "common.not_found"
    When a visitor asks for the availability of "<id>"
    Then the response status is 404
    And the error code is "common.not_found"

    Examples:
      | id                                   |
      | 01930000-0000-7000-8000-00000000dead |
      | not-an-id                            |
