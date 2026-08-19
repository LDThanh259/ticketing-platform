Backend modules and how to extend

This folder contains placeholder domain modules used to organize the backend foundation for Sprint 01.

Modules:
- Identity
- Catalog
- MapDefinition
- Inventory
- Booking
- Payment
- Ticketing
- Admission

Each module contains an extension method to register its services with the DI container. Implement controllers, services and persistence inside the module folder.

Dependency rules are in ModuleDependencyRules.md. Keep health and logging out of business code and avoid putting secrets in responses.
