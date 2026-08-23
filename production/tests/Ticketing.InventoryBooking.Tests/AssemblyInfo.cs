using Xunit;

// Tắt parallel test giữa các collection — tránh vượt max_connections Postgres (100)
// và tránh xung đột reset DB giữa các fixture dùng chung server Postgres.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
