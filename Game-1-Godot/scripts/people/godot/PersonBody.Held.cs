namespace Game1.Godot;

// The held half of PersonBody (people spec 5.14, 14.1.2.5; created empty by F1b, filled by WE5).
//
// WHY AN EMPTY PARTIAL NOW. Revision 4 builds armor and weapons in parallel, in separate sandboxes, and a file has one
// owner per step (D156); the sandbox merge refuses any change outside its task's ownership globs (D180). PersonBody.cs
// belongs to the Foundation (F2e: the material per LOD and the LOD-H rung) and is frozen for both tracks, while the
// weapons track must add the held items' attach nodes, grips, the bow string and the holsters to the body (spec 5.14.2).
// So the body is split by owner before either track starts: this file is the weapons track's (WE5), and armor needs no
// PersonBody edit at all, because worn looks arrive through PeopleLibrary. Nothing is declared here yet, so the body
// behaves exactly as before the split.
public partial class PersonBody
{
}
