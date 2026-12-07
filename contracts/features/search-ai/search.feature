@service:search-ai
Feature: Product search, home feed and category browse
  Anyone can list Active products, search them by keyword, browse a category and filter by price
  (FR-SRCH-001, FR-SRCH-002, FR-SRCH-003, FR-SRCH-005, FR-SRCH-007, FR-SRCH-008, FR-SRCH-012).
  The category tree is 1 > 11 > 111 and 12, plus the top categories 2 and 3.

  @operation:searchProducts @FR-SRCH-012 @UC-007
  Scenario: Without parameters the newest 20 products come first
    Given the search index holds 25 products numbered oldest first
    When a shopper searches with ""
    Then the response status is 200
    And there are 20 results
    And the first result is "Sản phẩm 25"
    And the page is 1 of size 20 with 25 matches

  @operation:searchProducts @FR-SRCH-012
  Scenario: An empty index answers with no results
    Given an empty search index
    When a shopper searches with ""
    Then the response status is 200
    And there are 0 results
    And the page is 1 of size 20 with 0 matches

  @operation:searchProducts @FR-SRCH-001 @FR-SRCH-002 @UC-007
  Scenario: A keyword matches with or without diacritics
    Given the search index holds these products:
      | title            |
      | Áo khoác gió nam |
      | Đồng hồ          |
    When a shopper searches with "q=áo khoác"
    Then the result titles are "Áo khoác gió nam"
    When a shopper searches with "q=ao khoac"
    Then the result titles are "Áo khoác gió nam"
    When a shopper searches with "q=dong ho"
    Then the result titles are "Đồng hồ"

  @operation:searchProducts @FR-SRCH-001
  Scenario: A blank keyword is no keyword
    Given the search index holds these products:
      | title            |
      | Đồng hồ          |
      | Áo khoác gió nam |
    When a shopper searches with "q=%20%20"
    Then the response status is 200
    And the result titles are "Áo khoác gió nam,Đồng hồ"

  @operation:searchProducts @FR-SRCH-001
  Scenario: A keyword and a category cannot be combined
    When a shopper searches with "q=ao&categoryId=1"
    Then the response status is 400
    And the error code is "common.validation_failed"
    And the field "categoryId" is rejected with "search.category_with_query"

  @operation:searchProducts @FR-SRCH-008
  Scenario: A category cannot be sorted by relevance
    When a shopper searches with "categoryId=1&sort=relevance"
    Then the response status is 400
    And the error code is "common.validation_failed"
    And the field "sort" is rejected with "search.sort_invalid"

  @operation:searchProducts @FR-SRCH-003 @UC-007
  Scenario: A browsed category comes with its path and sub-categories
    Given an empty search index
    When a shopper searches with "categoryId=111"
    Then the response status is 200
    And the browsed category path is "1,11"
    And the sub-categories are ""
    When a shopper searches with "categoryId=1"
    Then the browsed category path is ""
    And the sub-categories are "11:more,12:leaf"

  @operation:searchProducts @FR-SRCH-003
  Scenario: A category with no product at or below it is empty
    Given the search index holds these products:
      | title            | category |
      | Áo khoác gió nam | 111      |
    When a shopper searches with "categoryId=3"
    Then the response status is 200
    And there are 0 results
    And the page is 1 of size 20 with 0 matches

  @operation:searchProducts @FR-SRCH-003
  Scenario: An unknown category is not found
    When a shopper searches with "categoryId=999999"
    Then the response status is 404
    And the error code is "common.not_found"

  @operation:searchProducts @FR-SRCH-005 @UC-007
  Scenario: A product matches when one variant is inside the price range
    Given the search index holds these products:
      | title            | prices        |
      | Áo khoác gió nam | 150000 350000 |
      | Đồng hồ          | 900000        |
    When a shopper searches with "maxPrice=200000"
    Then the response status is 200
    And the result titles are "Áo khoác gió nam"

  @operation:searchProducts @FR-SRCH-005
  Scenario: A minimum above the maximum is refused
    When a shopper searches with "minPrice=300000&maxPrice=200000"
    Then the response status is 400
    And the error code is "search.price_range_invalid"

  @operation:searchProducts @FR-SRCH-007 @UC-007
  Scenario: A result shows its title, price range and shop
    Given the search index holds these products:
      | title            | prices        | shop    |
      | Áo khoác gió nam | 150000 350000 | Tiệm Áo |
      | Đồng hồ          | 900000        | Tiệm Giờ |
    When a shopper searches with ""
    Then the response status is 200
    And the result "Áo khoác gió nam" costs 150000 to 350000 VND from shop "Tiệm Áo"
    And the result "Đồng hồ" costs 900000 to 900000 VND from shop "Tiệm Giờ"
