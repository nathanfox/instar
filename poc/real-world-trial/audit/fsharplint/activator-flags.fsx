// #72 evidence: Activator.CreateInstance with BindingFlags 0 (Instance &&& Public) falls back to Instance ||| Public.
open System
open System.Reflection
type private C<'T>() = member _.X = 1
let t = typedefof<C<_>>.MakeGenericType([| typeof<int> |])
for flags in [ BindingFlags.Instance ||| BindingFlags.Public; BindingFlags.Instance &&& BindingFlags.Public ] do
    let o = Activator.CreateInstance(t, flags, binder = null, args = Array.empty, culture = null)
    printfn "flags %A (%d): created %s" flags (int flags) (o.GetType().Name)
