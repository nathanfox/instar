/// Recursion and loops. Several mutants here never terminate: infinite recursion, which can
/// crash the test process with a stack overflow, or an infinite loop, which needs a timeout.
/// Both count as killed, because the behaviour changed; the tool has to survive them.
module EdgeCases.Core.Loops

/// `n - 1` -> `n + 1` recurses forever. The boundary mutant (`n < 1`) is equivalent, because 1 * fact 0 = 1.
let rec factorial (n: int) =
    if n <= 1 then 1 else n * factorial (n - 1) //@ numlit=killed; boundary=equiv; *=killed

let rec isEven (n: int) = if n = 0 then true else isOdd (n - 1) //@ numlit=killed; *=killed
and isOdd (n: int) = if n = 0 then false else isEven (n - 1) //@ numlit=killed; *=killed

/// `rest > 0` -> `rest >= 0` loops forever once rest reaches 0.
let digitSum (n: int) =
    let mutable rest = abs n
    let mutable sum = 0 //@ numlit=killed

    while rest > 0 do //@ *=killed
        sum <- sum + rest % 10 //@ *=killed
        rest <- rest / 10 //@ *=killed

    sum

let sumTo (n: int) =
    let mutable s = 0 //@ numlit=killed

    for i in 1..n do //@ numlit=killed
        s <- s + i //@ *=killed

    s

let reverseString (s: string) =
    let chars = s.ToCharArray()
    let mutable result = ""

    for i = chars.Length - 1 downto 0 do //@ numlit=killed; *=killed
        result <- result + string chars.[i] //@ empty=killed; arith=dropped|killed; *=killed

    result
