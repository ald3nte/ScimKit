# Third-Party Notices

ScimKit includes or depends on the following third-party software. These
components are governed by their own licenses, independent of ScimKit's
Small Business/Commercial dual license.

## Microsoft.EntityFrameworkCore

- Project: Entity Framework Core
- Website: https://learn.microsoft.com/ef/core/
- License: MIT License
- Version: `10.0.16` on `net10.0`, `11.0.1` on `net11.0`
- Used by: `ScimKit.EntityFrameworkCore`

## Microsoft.EntityFrameworkCore.Relational

- Project: Entity Framework Core Relational
- Website: https://learn.microsoft.com/ef/core/
- License: MIT License
- Version: `10.0.16` on `net10.0`, `11.0.1` on `net11.0`
- Used by: `ScimKit.EntityFrameworkCore`

## Microsoft.AspNetCore.TestHost and Microsoft.AspNetCore.Mvc.Testing

- Project: ASP.NET Core testing infrastructure
- Website: https://learn.microsoft.com/aspnet/core/
- License: MIT License
- Version: `10.0.16` on `net10.0`, `11.0.1` on `net11.0`
- Used by: `ScimKit.Testing`

## .NET runtime / framework references

- `ScimKit.AspNetCore` and `ScimKit.Testing` reference the
  `Microsoft.AspNetCore.App` shared framework supplied by the .NET runtime; it
  is not redistributed in the packages.
- Test-only dependencies (xUnit, Microsoft.NET.Test.Sdk, BenchmarkDotNet and
  SQLite provider used by the tests) are used for building and testing this
  repository and are not part of the shipped packages.

## Brand assets

The ScimKit name, icon and site copy are original project assets. Third-party
product names and trademarks remain the property of their respective owners.
