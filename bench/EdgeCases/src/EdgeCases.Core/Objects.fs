/// Object-oriented F#: interfaces, abstract classes, overrides, object expressions,
/// mutable members, structs and custom equality.
module EdgeCases.Core.Objects

type IShape =
    abstract Area: float
    abstract Name: string

type Square(side: float) =
    interface IShape with
        member _.Area = side * side //@ *=killed
        member _.Name = "square" //@ *=killed

[<AbstractClass>]
type Animal(name: string) =
    member _.Name = name
    abstract Sound: string
    default _.Sound = "..." //@ *=killed
    member this.Speak() = this.Name + " says " + this.Sound //@ arith=dropped|killed; *=killed

type Dog(name: string) =
    inherit Animal(name)
    override _.Sound = "woof" //@ *=killed

type Cat(name: string) =
    inherit Animal(name)

/// Planted gaps: withdrawing exactly the balance is never tested, and the
/// exception message is never checked.
type Account(initial: decimal) =
    let mutable balance = initial
    member _.Balance = balance

    member _.Withdraw(amount: decimal) =
        if amount > balance then //@ boundary=survived; *=killed
            failwith "insufficient funds" //@ string=survived; *=killed

        balance <- balance - amount //@ *=killed

let circle (r: float) =
    { new IShape with
        member _.Area = System.Math.PI * r * r //@ *=killed
        member _.Name = "circle" } //@ *=killed

[<Struct>]
type Point =
    { X: int
      Y: int }

    member p.ManhattanDistance = abs p.X + abs p.Y //@ *=killed

/// Swapping ToUpperInvariant for ToLowerInvariant in GetHashCode keeps the equality contract; only the hash value changes.
[<CustomEquality; NoComparison>]
type CaseInsensitive =
    { Value: string }

    override this.Equals(other) =
        match other with
        | :? CaseInsensitive as o -> System.String.Equals(this.Value, o.Value, System.StringComparison.OrdinalIgnoreCase) //@ stringmethod=killed; *=killed
        | _ -> false //@ *=killed

    override this.GetHashCode() =
        this.Value.ToUpperInvariant().GetHashCode() //@ stringmethod(ToLowerInvariant)=equiv-given; stringmethod=killed; modulefn=equiv-given; *=killed
