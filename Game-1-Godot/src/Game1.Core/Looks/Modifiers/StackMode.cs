namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// The strangler switch of the two domains the game draws today through the stack's future path: creatures and
/// effects (FOLD_IN 3.1 StackMode.cs, 3.6). <see cref="Legacy"/> is today's code, untouched until VS11 deletes it;
/// <see cref="Systemic"/> is the stack. It is carried on the resolver inputs, the body resolver call and the effect
/// director (VS2-VS4, VS10 wire it); there is deliberately no static global, so two callers in one process can never
/// read each other's mode. People and gear need no switch: people have one path, and armor and held items are wired
/// into the Layered and Composed paths the game does not use until AR8 and WE9.
///
/// The equivalence harness's configuration (FOLD_IN 3.6, route 1's immunity and hosts by part ID over the
/// legacy-equivalent fixture catalog) is NOT a member: tests build it, and no game setting can select it.
/// </summary>
public enum StackMode { Legacy = 0, Systemic = 1 }
