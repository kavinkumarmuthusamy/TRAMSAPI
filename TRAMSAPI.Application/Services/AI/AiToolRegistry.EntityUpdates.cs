using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiToolRegistry
{
    private static IReadOnlyList<AiToolDescriptor> BuildEntityUpdateTools() => new List<AiToolDescriptor>
    {
        new("update_vehicle",
            "Propose updating an existing fleet vehicle (all columns: registration number, type, brand, model, fuel, current km/hours, top speed, manufacturing year, supports implements, ownership, status, notes; shows old vs new diff and requires confirmation).",
            true, false, "vehicles", "Edit",
            Schema(new()
            {
                ["vehicleId"] = Prop("integer", "Exact vehicle ID if known"),
                ["targetQuery"] = Prop("string", "Existing vehicle plate/model keyword to locate the record when vehicleId omitted"),
                ["vehicleNumber"] = Prop("string", "New or existing vehicle registration number"),
                ["typeName"] = Prop("string", "Updated vehicle type name (e.g. Tractor, Lorry)"),
                ["brandName"] = Prop("string", "Updated brand name"),
                ["modelName"] = Prop("string", "Updated model name"),
                ["fuelName"] = Prop("string", "Updated fuel type name (e.g. Diesel, Petrol, Electric, CNG, Petrol + CNG)"),
                ["currentKilometers"] = Prop("number", "Updated current odometer / hour meter reading (>= 0)"),
                ["topSpeed"] = Prop("number", "Updated top speed in km/h (0-400)"),
                ["manufacturingYear"] = Prop("integer", "Updated 4-digit manufacturing year"),
                ["supportsImplements"] = Prop("boolean", "Whether vehicle supports attachments/implements"),
                ["ownershipType"] = Prop("string", "Own, Rental, or Lease"),
                ["vehicleStatus"] = Prop("string", "Active, Available, Maintenance, or Inactive"),
                ["description"] = Prop("string", "Updated notes/description (max 500 chars)")
            })),

        new("update_implement",
            "Propose updating an existing implement asset (all columns: name, category/master, ownership, status, notes; shows old vs new diff and requires confirmation).",
            true, false, "implements", "Edit",
            Schema(new()
            {
                ["implementAssetId"] = Prop("integer", "Exact implement asset ID if known"),
                ["implementCode"] = Prop("string", "Implement code e.g. IMP-0008 to locate the asset"),
                ["targetQuery"] = Prop("string", "Implement code or name keyword to locate the asset"),
                ["implementName"] = Prop("string", "Updated display name of the implement"),
                ["implementCategory"] = Prop("string", "Updated implementation master/category name"),
                ["ownershipType"] = Prop("string", "Own, Rental, or Lease"),
                ["status"] = Prop("string", "Active, Available, Maintenance, or Inactive"),
                ["description"] = Prop("string", "Updated notes/description (max 500 chars)")
            })),

        new("update_rate_card",
            "Propose updating an existing rate card (all columns: name, vehicle type, vehicle, implement category, implement asset, customer, unit type, rate per unit, waiting charge/hr, active status, description; shows old vs new diff and requires confirmation).",
            true, false, "rate_cards", "Edit",
            Schema(new()
            {
                ["rateCardId"] = Prop("integer", "Exact rate card ID if known"),
                ["targetQuery"] = Prop("string", "Existing rate card name, vehicle plate, implement code, or keyword to locate the rate card"),
                ["rateCardName"] = Prop("string", "Updated rate card name (max 150 chars)"),
                ["vehicleTypeName"] = Prop("string", "Updated vehicle type scope (mutually exclusive with vehicleNumber)"),
                ["vehicleNumber"] = Prop("string", "Updated specific vehicle plate scope (mutually exclusive with vehicleTypeName)"),
                ["implementCategory"] = Prop("string", "Updated implement category/master scope (mutually exclusive with implementName)"),
                ["implementName"] = Prop("string", "Updated specific implement asset code/name scope (mutually exclusive with implementCategory)"),
                ["customerName"] = Prop("string", "Updated customer name, or empty/General for All Customers"),
                ["unitType"] = Prop("string", "Hours, Days, Kilometers, Trip, Load, Acre, Ton, Bag, Feet, or Fixed"),
                ["ratePerUnit"] = Prop("number", "Updated rate per unit in INR (> 0)"),
                ["waitingChargePerHour"] = Prop("number", "Updated waiting charge per hour in INR (>= 0)"),
                ["isActive"] = Prop("string", "Active or Inactive"),
                ["description"] = Prop("string", "Updated notes/description (max 500 chars)")
            })),

        new("update_user",
            "Propose updating an existing Client/Customer, Driver, Loader/Unloader, Operator, Helper, Conductor, or Owner profile (all columns: full name, role, phone, alternate phone, email, address, active status, and driver license/expiry/experience/specialization; shows old vs new diff and requires confirmation).",
            true, false, "settings", "Edit",
            Schema(new()
            {
                ["userId"] = Prop("integer", "Exact user ID if known"),
                ["targetQuery"] = Prop("string", "Existing user name, phone, or email to locate the user"),
                ["name"] = Prop("string", "Updated full name"),
                ["roleName"] = Prop("string", "Updated role name (Client/Customer, Driver, Loader/Unloader, Operator, Helper, Conductor, Owner)"),
                ["phoneNo"] = Prop("string", "Updated 10-digit mobile number"),
                ["alternatePhoneNo"] = Prop("string", "Updated alternate mobile number"),
                ["email"] = Prop("string", "Updated email address"),
                ["address"] = Prop("string", "Updated address"),
                ["isActive"] = Prop("string", "Active or Inactive"),
                ["licenseNo"] = Prop("string", "Updated driving license number (Driver/Operator)"),
                ["licenseExpiryDate"] = Prop("string", "Updated driving license expiry YYYY-MM-DD"),
                ["experienceYears"] = Prop("integer", "Updated years of experience (0-80)"),
                ["specialization"] = Prop("string", "Updated specialization e.g. Tractor, JCB, Lorry")
            }))
    };
}
