# ADR 010: Backend modular monolith before microservices

**Status:** Accepted  
**Date:** 2026-08-15  
**Related:** `docs/architecture/backend-modular-monolith.md`, `docs/domain/domain-model.md`, `production/backend/ModuleDependencyRules.md`

## Context

The backend currently runs as one ASP.NET Core API project with module placeholders for Identity, Catalog, MapDefinition, Inventory, Booking, Payment, Ticketing, and Admission. This is simpler to build and operate for MVP, but an unstructured monolith would make later scaling difficult.

The domain already has clear bounded contexts. The platform also contains high-consistency workflows around inventory, booking, payment, ticket issuance, and admission. Splitting these too early into microservices would add distributed transactions, network failure, contract versioning, and operational cost before module boundaries are proven.

## Decision

Use a **modular monolith** as the backend architecture baseline.

The system remains one deployable ASP.NET Core API during MVP, but each business capability must be implemented as an explicit module following DDD and Clean Architecture rules.

Core rules:

- Each module owns its domain model, application use cases, infrastructure adapters, and persistence access.
- Cross-module dependencies must go through contracts or integration events.
- Direct writes to another module's tables are forbidden.
- PostgreSQL remains the source of truth for booking and inventory consistency.
- Outbox/inbox is the default mechanism for async cross-module side effects.
- Modules may later be extracted to microservices only when their contracts, data ownership, observability, and operational ownership are mature.

## Consequences

Positive:

- Lower MVP operational complexity than microservices.
- Stronger boundaries than a folder-based monolith.
- Easier local development, debugging, migrations, and transactional consistency.
- Clear path to extract hot or independently owned modules later.

Negative:

- Requires discipline because all modules still live in one process.
- Namespace/folder boundaries are weaker than separate deployables unless enforced by tests.
- Some scaling limits remain process-wide until a module is extracted.

## Implementation notes

Future backend work should follow `docs/architecture/backend-modular-monolith.md`.

Near-term actions:

- Keep `Ticketing.Api` as a single project.
- Add module-internal `Api`, `Application`, `Domain`, `Infrastructure`, `Contracts`, and `Tests` folders as features are implemented.
- Add architecture tests to prevent forbidden namespace references.
- Split database ownership by module schema or clearly documented table ownership.
- Keep `Program.cs` as composition root, not a place for business workflow logic.

## Alternatives considered

### Plain monolith

Rejected. It is fast initially but would blur ownership of inventory, booking, payment, and ticketing. Later extraction would be risky because data access and business rules would likely be tangled.

### Microservices immediately

Rejected for MVP. The domain boundaries are promising but not yet validated by production workflows. Early microservices would add distributed consistency and operational overhead before there is enough evidence that the split is correct.

### Separate .NET projects for every module immediately

Deferred. Separate projects can improve enforcement, but starting with folders/namespaces is sufficient while the modules are still placeholders. Move to separate projects when architecture tests and namespace boundaries are not enough.
