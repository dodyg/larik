namespace Larik.Contracts;

public enum Rejection
{
    None = 0,
    UnsupportedSchema,
    WrongProject,
    StaleVersion,
    CounterExhausted,
    EmptyIdentity,
    DuplicateNode,
    DuplicateOperation,
    UnknownParent,
    ParentNotFolder,
    UnknownKind,
    SequenceGap,
    UnknownEvent,
    NotADocument,
    InvalidText,
    NotPermitted,
    StaleRevision,
    DuplicateRevision,
    ProjectExists,
    ParentNotWritable,
}
