namespace Identity.Domain;

/// <summary>
/// One of the 34 provinces and cities (Decision 19/2025/QĐ-TTg) with its official two-digit code (FEAT-011 D-4, D-5).
/// Names leave out "Tỉnh" and "Thành phố" so a change of status needs no edit.
/// </summary>
public sealed record Province(string Code, string Vi, string En)
{
    public static IReadOnlyList<Province> All { get; } =
    [
        new("01", "Hà Nội", "Hanoi"),
        new("04", "Cao Bằng", "Cao Bang"),
        new("08", "Tuyên Quang", "Tuyen Quang"),
        new("11", "Điện Biên", "Dien Bien"),
        new("12", "Lai Châu", "Lai Chau"),
        new("14", "Sơn La", "Son La"),
        new("15", "Lào Cai", "Lao Cai"),
        new("19", "Thái Nguyên", "Thai Nguyen"),
        new("20", "Lạng Sơn", "Lang Son"),
        new("22", "Quảng Ninh", "Quang Ninh"),
        new("24", "Bắc Ninh", "Bac Ninh"),
        new("25", "Phú Thọ", "Phu Tho"),
        new("31", "Hải Phòng", "Hai Phong"),
        new("33", "Hưng Yên", "Hung Yen"),
        new("37", "Ninh Bình", "Ninh Binh"),
        new("38", "Thanh Hóa", "Thanh Hoa"),
        new("40", "Nghệ An", "Nghe An"),
        new("42", "Hà Tĩnh", "Ha Tinh"),
        new("44", "Quảng Trị", "Quang Tri"),
        new("46", "Huế", "Hue"),
        new("48", "Đà Nẵng", "Da Nang"),
        new("51", "Quảng Ngãi", "Quang Ngai"),
        new("52", "Gia Lai", "Gia Lai"),
        new("56", "Khánh Hòa", "Khanh Hoa"),
        new("66", "Đắk Lắk", "Dak Lak"),
        new("68", "Lâm Đồng", "Lam Dong"),
        new("75", "Đồng Nai", "Dong Nai"),
        new("79", "TP Hồ Chí Minh", "Ho Chi Minh City"),
        new("80", "Tây Ninh", "Tay Ninh"),
        new("82", "Đồng Tháp", "Dong Thap"),
        new("86", "Vĩnh Long", "Vinh Long"),
        new("91", "An Giang", "An Giang"),
        new("92", "Cần Thơ", "Can Tho"),
        new("96", "Cà Mau", "Ca Mau"),
    ];

    public static Province? Find(string? code) => All.FirstOrDefault(p => p.Code == code);
}
