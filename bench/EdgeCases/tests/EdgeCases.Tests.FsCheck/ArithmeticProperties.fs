/// Arithmetic.fs tested with properties only, as the FsCheck leg of the cross-check.
module EdgeCases.Tests.FsCheck.ArithmeticProperties

open FsCheck.Xunit
open EdgeCases.Core.Arithmetic

[<Property>]
let ``add matches +`` (a: int) (b: int) = add a b = a + b

[<Property>]
let ``subtract matches -`` (a: int) (b: int) = subtract a b = a - b

[<Property>]
let ``multiply matches *`` (a: int) (b: int) = multiply a b = a * b

[<Property>]
let ``divide matches /`` (a: int) (b: int) = b = 0 || (a = System.Int32.MinValue && b = -1) || divide a b = a / b

[<Property>]
let ``remainder matches %`` (a: int) (b: int) = b = 0 || (a = System.Int32.MinValue && b = -1) || remainder a b = a % b

[<Property>]
let ``isPositive matches > 0`` (n: int) = isPositive n = (n > 0)

[<Property>]
let ``clamp stays in range and keeps in-range values`` (a: int) (b: int) (n: int) =
    let lo, hi = min a b, max a b
    clamp lo hi n = max lo (min hi n)
