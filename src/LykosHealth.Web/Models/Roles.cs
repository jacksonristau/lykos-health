namespace LykosHealth.Web.Models;

public static class Roles
{
    public const string Staff = "Staff";
    public const string Admin = "Admin";
    public static readonly string[] All = [Staff, Admin];
}

public static class Policies
{
    public const string StaffArea = "StaffArea";
    public const string AdminArea = "AdminArea";
}
