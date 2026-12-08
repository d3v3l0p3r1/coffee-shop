---
tags:
  - type/folder
  - type/template
aliases:
  - templates
  - Module template
---

# templates

`module/` is the `dotnet new` template **coffeeshop-module** (`.template.config/template.json`, `sourceName` = `Sample`, lower-case `sample` replaced by the lower-case name). It produces the three projects of a module plus its `README.md`. Back to [[CLAUDE|agent guide]].

```bash
dotnet new install ./templates/module
cd src/Modules && dotnet new coffeeshop-module -n Bakery
```

Everything under `module/` is **template content** copied into new modules, so no folder notes live there. When you change the module shape (layout, base types, test setup), change the template in the same PR and keep [[src/Modules/README|Modules]] in sync. The template projects are not in `CoffeeShop.slnx`, so CI does not build them: check a change by generating a module from it.
