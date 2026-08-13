# Production Tests

Production test scaffold.

Included baseline:

- Unit coverage for required JWT configuration.
- Project reference to the production backend to ensure the API scaffold compiles with tests.

Required production follow-up:

- Add integration tests with PostgreSQL containers.
- Add auth negative-path tests for missing, invalid, expired and insufficient-permission tokens.
- Add VNPAY fixture tests, OpenAPI contract validation and E2E critical flows.
