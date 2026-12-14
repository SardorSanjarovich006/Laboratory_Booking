using LaboratoryBooking.Models;

namespace LaboratoryBooking.Services;

public enum Permission
{
    ViewEquipment,
    ViewUsers,
    ViewCertificates,
    ViewOwnCertificate,
    ViewAudit,
    ManageRoles,
    RenewCertificate,
    CreateBooking,
    ViewBookings,
    ApproveBooking,
    RejectBooking,
    CheckOutEquipment,
    CompleteBooking,
    CancelBooking
}

public sealed class RbacPolicyService
{
    private readonly SecurityDatabase _database;

    public RbacPolicyService(SecurityDatabase database)
    {
        _database = database;
    }

    public bool IsAllowed(UserRole role, Permission permission) =>
        _database.IsPermissionGranted(role, permission);
}
