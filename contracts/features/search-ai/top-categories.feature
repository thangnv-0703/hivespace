@service:search-ai
Feature: Top categories
  Every top-level category, the ones with the most Active products first (FR-SRCH-004).

  @operation:listTopCategories @FR-SRCH-004 @UC-007
  Scenario: Categories are ordered by their products and include empty ones
    Given the search index holds these products:
      | title    | category |
      | Sách một | 3        |
      | Sách hai | 3        |
      | Áo khoác | 111      |
    When a shopper requests the top categories
    Then the response status is 200
    And the top categories are "3,1,2"
    And the top category 1 has the image "https://example.com/fashion.jpg"
    And the top category 2 has a null image

  @operation:listTopCategories @operation:searchProducts @FR-SRCH-004
  Scenario: A category without products is last and browses as empty
    Given the search index holds these products:
      | title    | category |
      | Áo khoác | 111      |
    When a shopper requests the top categories
    Then the top categories are "1,2,3"
    When a shopper searches with "categoryId=3"
    Then the response status is 200
    And the page is 1 of size 20 with 0 matches
