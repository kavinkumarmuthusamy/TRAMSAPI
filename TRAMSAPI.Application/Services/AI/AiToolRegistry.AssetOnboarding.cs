using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiToolRegistry
{
    private static IReadOnlyList<AiToolDescriptor> BuildAssetOnboardingTools() => new List<AiToolDescriptor>
    {
        new("create_vehicle",
            "Propose creating a new fleet vehicle from uploaded photo(s) or chat details (auto-fills Category, Type, Brand, Fuel, Plate, Meter Reading and attaches chosen Studio or Original image; requires user confirmation).",
            true, false, "vehicles", "Create",
            Schema(new()
            {
                ["vehicleNumber"] = Prop("string", "Vehicle registration plate number e.g. TN36BT9246 (required)"),
                ["categoryName"] = Prop("string", "Vehicle category name e.g. Tractor, Commercial, Earthmover"),
                ["typeName"] = Prop("string", "Vehicle type name e.g. Tractor, Lorry, Backhoe Loader, Excavator, Harvester"),
                ["brandName"] = Prop("string", "Brand name e.g. Mahindra, Swaraj, John Deere, Ashok Leyland, Tata, Maruti Suzuki"),
                ["modelName"] = Prop("string", "Model name e.g. NOVO 755 DI, 855 FE, Nexon EV, Super Carry S-CNG"),
                ["fuelName"] = Prop("string", "Fuel type e.g. Diesel, Petrol, Electric, CNG, LPG, Petrol + CNG, Petrol + Electric"),
                ["currentKilometers"] = Prop("number", "Current odometer/hour meter reading (>= 0)"),
                ["topSpeed"] = Prop("number", "Recommended top speed in km/h (>= 0)"),
                ["manufacturingYear"] = Prop("integer", "Optional 4-digit manufacturing year"),
                ["supportsImplements"] = Prop("boolean", "True if attachment/implement capable (e.g. Tractor)"),
                ["ownershipType"] = Prop("string", "Own, Rental, or Lease (default Own)"),
                ["vehicleStatus"] = Prop("string", "Active, Available, Maintenance, or Inactive (default Active)"),
                ["imageMediaAssetId"] = Prop("integer", "Optional uploaded AI mediaAssetId (studio cutout or original) to save permanently against this vehicle"),
                ["imageSelectionMode"] = Prop("string", "studio (background removed & centered) or original"),
                ["description"] = Prop("string", "Optional specs/notes")
            }, "vehicleNumber")),

        new("create_implement",
            "Propose creating 1 or more implement assets of the same type (e.g. Rotavator, Kalappai, Spring Cultivator, Trailer) with auto-generated unique ImplementCode per item (requires user confirmation).",
            true, false, "implements", "Create",
            Schema(new()
            {
                ["implementCategory"] = Prop("string", "Implementation master category e.g. Rotavator, Kalappai, Spring Cultivator, Trailer"),
                ["implementName"] = Prop("string", "Display name e.g. Gear Drive Rotavator, 3 Tyne Kalappai, Spring Cultivator"),
                ["compatibleVehicleType"] = Prop("string", "Compatible vehicle type e.g. Tractor (used if master is created)"),
                ["ownershipType"] = Prop("string", "Own, Rental, or Lease (default Own)"),
                ["status"] = Prop("string", "Active, Available, Maintenance, or Inactive (default Active)"),
                ["count"] = Prop("integer", "Number of identical implement records to create (1 to 20, default 1; each gets an auto-generated code)"),
                ["imageMediaAssetId"] = Prop("integer", "Optional uploaded AI mediaAssetId to save permanently against this implement"),
                ["imageUrl"] = Prop("string", "Optional HTTPS catalog photo URL"),
                ["imageSelectionMode"] = Prop("string", "catalog or original"),
                ["description"] = Prop("string", "Optional specs/notes")
            }, "implementName")),

        new("create_implements_batch",
            "Propose creating multiple distinct implement assets in one confirmation card, each with its own count (1 to 20) and photo; every created asset receives an auto-generated unique ImplementCode.",
            true, false, "implements", "Create",
            Schema(new()
            {
                ["items"] = new Dictionary<string, object>
                {
                    ["type"] = "array",
                    ["description"] = "List of implement cards (1 to 10 cards, max 20 total assets created)",
                    ["items"] = new Dictionary<string, object>
                    {
                        ["type"] = "object",
                        ["properties"] = new Dictionary<string, object>
                        {
                            ["implementCategory"] = Prop("string", "Implementation master category e.g. Rotavator, Kalappai, Spring Cultivator"),
                            ["implementName"] = Prop("string", "Display name for this implement card"),
                            ["compatibleVehicleType"] = Prop("string", "Compatible vehicle type e.g. Tractor"),
                            ["ownershipType"] = Prop("string", "Own, Rental, or Lease (default Own)"),
                            ["status"] = Prop("string", "Active, Available, Maintenance, or Inactive (default Active)"),
                            ["count"] = Prop("integer", "Number of identical implement records to create (1 to 20, default 1)"),
                            ["imageMediaAssetId"] = Prop("integer", "Optional uploaded AI mediaAssetId to save permanently"),
                            ["imageUrl"] = Prop("string", "Optional HTTPS catalog photo URL"),
                            ["imageSelectionMode"] = Prop("string", "catalog or original"),
                            ["description"] = Prop("string", "Optional specs or notes")
                        }
                    }
                }
            }, "items")),

        new("enrich_asset_specs",
            "Decode an Indian vehicle plate (state, RTO office, plate color -> EV/Commercial/Rental), identify Brand/Model/Fuel (including joined fuels like Petrol + CNG or EV) across 3rd-party AI + fleet KB, and collect all missing specs from even a single clue.",
            false, false, "ai_assistant", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Any plate, brand, model, or implement clue e.g. 'TN36AT4609', 'Swaraj 855 FE', 'Tata Nexon EV', 'Maruti Eeco Petrol + CNG'"),
                ["vehicleNumber"] = Prop("string", "Optional registration plate number"),
                ["plateColor"] = Prop("string", "Optional visual plate color: white, yellow, green, black, red"),
                ["brandName"] = Prop("string", "Optional brand hint"),
                ["modelName"] = Prop("string", "Optional model hint"),
                ["fuelName"] = Prop("string", "Optional fuel or joined fuel e.g. EV, Diesel, Petrol + CNG"),
                ["useMultiAi"] = Prop("boolean", "Use enabled 3rd-party AI consensus alongside TRAMS KB (default true)")
            }, "query"))
    };
}
