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
    public bool IsAllowed(UserRole role, Permission permission)
    {
        return (role, permission) switch
        {
            (_, Permission.ViewEquipment) => true,
            (UserRole.DepartmentHead, Permission.ViewUsers) => true,
            (UserRole.DepartmentHead, Permission.ViewAudit) => true,
            (UserRole.DepartmentHead, Permission.ManageRoles) => true,
            (UserRole.DepartmentHead or UserRole.LabAssistant, Permission.ViewCertificates) => true,
            (UserRole.Student, Permission.ViewOwnCertificate) => true,
            (UserRole.DepartmentHead or UserRole.LabAssistant, Permission.RenewCertificate) => true,
            (UserRole.Student, Permission.CreateBooking) => true,
            (UserRole.Student or UserRole.LabAssistant or UserRole.DepartmentHead, Permission.ViewBookings) => true,
            (UserRole.DepartmentHead, Permission.ApproveBooking) => true,
            (UserRole.DepartmentHead, Permission.RejectBooking) => true,
            (UserRole.LabAssistant, Permission.CheckOutEquipment) => true,
            (UserRole.LabAssistant, Permission.CompleteBooking) => true,
            (UserRole.Student, Permission.CancelBooking) => true,
            (UserRole.DepartmentHead, Permission.CancelBooking) => true,
            _ => false
        };
    }
}
