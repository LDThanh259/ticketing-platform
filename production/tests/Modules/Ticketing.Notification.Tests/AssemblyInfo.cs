using Xunit;

// Test của module này dùng EF InMemory và các harness có state ghi (Fake* đếm số lần gửi).
// Chạy song song giữa các class dễ sinh nhiễu khiến test fail theo thứ tự chạy, nên chạy tuần tự.
// Mỗi test vẫn dùng database InMemory riêng (xem TestDb.Create).
[assembly: CollectionBehavior(DisableTestParallelization = true)]