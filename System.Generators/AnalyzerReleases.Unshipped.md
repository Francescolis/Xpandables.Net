; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
XDQ001 | Usage | Error | Argument type must be partial
XDQ002 | Usage | Error | Argument type shape not supported
XDQ003 | Usage | Error | Int property cannot carry a paging marker
XDQ004 | Usage | Error | DataQueryBuilder result is discarded
XDQ005 | Usage | Error | A compiled statement holds a placeholder
XDQ006 | Usage | Warning | A compiled statement fixes a changing value
XDQ007 | Usage | Warning | Paged sequence whose pagination is read is not disposed
XSR001 | Usage | Warning | Service type cannot be registered
XCT001 | Usage | Error | Duplicate cache type name
XCT002 | Usage | Error | Cache type name, event name or alias is empty
XCT003 | Usage | Error | Duplicate event name or alias
XCT004 | Usage | Error | Event version is not positive
XPG001 | Usage | Error | Paged counterpart missing
XPG002 | Usage | Error | Owning class must be partial
XPG003 | Usage | Error | Required type not found
XPG004 | Usage | Error | Operator claimed twice
XHG001 | Usage | Warning | Handler type cannot be referenced by generated code
XHG002 | Usage | Warning | Open-generic behavior matches no request
XHG003 | Usage | Info | Request has no handler in this assembly
XHG004 | Usage | Error | Request marker that no behavior serves
XHG005 | Usage | Error | Request marker whose behavior is not referenced
XHG006 | Usage | Error | Request has two handlers
XHG007 | Usage | Error | Idempotent request without a unit of work
XSR002 | Usage | Warning | Endpoint route cannot be registered
XVA001 | Usage | Warning | Validator or validated type not accessible from generated code
XVA002 | Usage | Warning | Generic validator or validated type
XVA003 | Usage | Error | Validation attribute cannot be rebuilt by generated code
XVA004 | Usage | Error | Validated type without validator
XDR001 | Usage | Error | Data record has no usable constructor
XDR002 | Usage | Error | Data record column type not supported
XDR003 | Usage | Error | Data record type not supported
XDR004 | Usage | Error | Concurrency check column not supported
XDR005 | Usage | Warning | Generated column cannot be refreshed
XDR006 | Usage | Error | Two properties map to one column
XDV001 | Usage | Error | Data value has no single scalar value
XDV002 | Usage | Error | Data value primitive is not a column type
XDV003 | Usage | Error | Data value type not supported
XOJ001 | Usage | Warning | Optional<T> converter cannot be generated
XEC001 | Usage | Warning | Event consumer cannot be referenced by generated code
XEC002 | Usage | Warning | Open-generic event consumer matches no event
XRR001 | Usage | Error | REST attribute cannot be rebuilt
XRR002 | Usage | Error | REST request is file-local
XRR003 | Usage | Error | Stream element type not accessible
XRR004 | Usage | Error | Several REST attributes
XRR005 | Usage | Error | REST request must be partial
XGN001 | Usage | Warning | Generated type collides with a referenced assembly's
XSG001 | Usage | Warning | Saga cannot be registered by generated code
