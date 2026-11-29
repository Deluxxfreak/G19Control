namespace G19Control.Core.ProfileContainer;

public enum ContainerMode : byte
{
    Single = ContainerConstants.ModeSingle,
    AB = ContainerConstants.ModeAB,
}

public enum SlotRole : byte
{
    None = 0,
    Active = 1,
    Backup = 2,
}
