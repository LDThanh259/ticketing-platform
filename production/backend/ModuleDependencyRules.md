Module dependency rules (foundation)

- Keep vertical domain modules (Identity, Catalog, MapDefinition, Inventory, Booking, Payment, Ticketing, Admission) small and independent.
- Allowed dependencies:
  - Identity: none depends on Identity for auth primitives but may be referenced for user claims.
  - Catalog -> MapDefinition (read-only definitions)
  - Booking -> Inventory, Payment, Identity
  - Ticketing -> Booking, Inventory
  - Admission -> Ticketing, Identity
- Disallowed: cross-cutting direct data access between domain modules. Use defined application services or events/outbox for cross-module communication.
- Health and observability components should not expose secrets or contain business data.

Rationale: Keep module boundaries explicit to enable future split into microservices without tight coupling.
