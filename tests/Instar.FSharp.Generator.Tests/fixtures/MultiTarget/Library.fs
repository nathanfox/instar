module MultiTarget

#if NET10_0_OR_GREATER
let framework = Core.greeting + " from net10.0"
#else
let framework = Core.greeting + " from netstandard2.0"
#endif
