@service:identity
Feature: Public shop page data
  Anyone reads a shop's public profile and the list of provinces without signing in (FR-SHOP-009, FR-SHOP-014, UC-030).
  The profile never carries the contact, the address detail or the payout.

  Background:
    Given a signed-in user with a verified email "an@example.com"
    And the user registered a shop named "Tiệm Bánh An" of type "individual" and refreshed the token

  @operation:getShop @FR-SHOP-009 @UC-030
  Scenario: A visitor reads a just-registered shop without a token (AC-011-1.1, 1.4, 1.10, 4.2)
    When a visitor opens the public page of the user's shop
    Then the response status is 200
    And the public shop is named "Tiệm Bánh An" of seller type "individual"
    And the public shop has no description and no province
    And the public shop was joined today

  @operation:getShop @FR-SHOP-009 @UC-030
  Scenario: The description is returned as the seller wrote it (AC-011-1.5)
    When the user saves the shop profile with name "Tiệm Bánh An" and description "Dòng 1\n<b>giảm giá</b>"
    And a visitor opens the public page of the user's shop
    Then the public shop has the description "Dòng 1\n<b>giảm giá</b>"

  @operation:getShop @FR-SHOP-009 @UC-030 @NFR-LEG-001
  Scenario: Only the public keys come back, to the owner and to a visitor alike (AC-011-1.6)
    Given the user saved a pickup address with province code "79" and a payout
    When a visitor opens the public page of the user's shop
    Then the public shop has exactly the keys shopId, name, description, sellerType, province and joinedAt
    And the public shop does not contain any of the saved contact, address detail or payout values
    When the user opens the public page of their own shop with their token
    Then the public shop is the same as the visitor saw

  @operation:getShop @FR-SHOP-013 @UC-030
  Scenario: The province has both names (AC-011-1.7, 1.9)
    Given the user saved a pickup address with province code "01" and a payout
    When a visitor opens the public page of the user's shop
    Then the public shop province is "01", "Hà Nội" and "Hanoi"

  @operation:getShop @FR-SHOP-009 @UC-030
  Scenario: An unknown and a malformed id give the same answer (AC-011-1.8)
    When a visitor opens the public page of the shop "0198a1b2-0000-7000-8000-000000000001"
    Then the response status is 404
    And the error code is "common.not_found"
    And the error body is remembered
    When a visitor opens the public page of the shop "not-a-uuid"
    Then the response status is 404
    And the error body is the one remembered

  @operation:getShop @FR-SHOP-013 @UC-030
  Scenario: Changes show at once (AC-011-5.1, 5.3, 5.4)
    When the user saves the shop profile with name "Tiệm Bánh Mới" and description "Mới"
    And a visitor opens the public page of the user's shop
    Then the public shop is named "Tiệm Bánh Mới" of seller type "individual"
    And the public shop has the description "Mới"
    When the user saves the pickup address with province code "48"
    And a visitor opens the public page of the user's shop
    Then the public shop province is "48", "Đà Nẵng" and "Da Nang"
    When the user saves the pickup address with province code "92"
    And a visitor opens the public page of the user's shop
    Then the public shop province is "92", "Cần Thơ" and "Can Tho"

  @operation:listProvinces @FR-SHOP-014
  Scenario: The 34 provinces are public (AC-011-6.1)
    When a visitor lists the provinces
    Then the response status is 200
    And there are 34 provinces with unique two-digit codes and both names
