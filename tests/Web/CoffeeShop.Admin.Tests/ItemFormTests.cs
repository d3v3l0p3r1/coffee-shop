using CoffeeShop.Admin.Api;
using CoffeeShop.Admin.Forms;
using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Admin.Tests;

/// <summary>The item editor's checks mirror the server's (Catalog <c>MenuValidator</c>), with the same field keys.</summary>
public sealed class ItemFormTests
{
    [Fact]
    public void A_blank_item_names_every_missing_field()
    {
        var form = new ItemForm { Sizes = [new SizeRow()] };

        var errors = form.Validate();

        Assert.Equal(["name", "categoryId", "sizes[0].sizeCode", "sizes[0].name", "sizes[0].price"], errors.All.Keys);
    }

    [Fact]
    public void Limits_negative_numbers_and_duplicate_size_codes_are_refused()
    {
        var form = Valid();
        form.Name = new string('x', 61);
        form.Description = new string('d', 301);
        form.Calories = -1;
        form.Allergens = ["  "];
        form.Sizes = [new SizeRow { SizeCode = "M", Name = "Medium", Price = 5m }, new SizeRow { SizeCode = "M ", Name = "Also medium", Price = -0.01m }];

        var errors = form.Validate();

        Assert.Equal(["name", "description", "calories", "allergens", "sizes[1].price", "sizes"], errors.All.Keys);
        Assert.Equal("Each size code once.", errors["sizes"]);
    }

    [Fact]
    public void A_valid_item_passes_and_its_request_is_trimmed()
    {
        var form = Valid();
        form.Name = "  Latte ";
        form.Allergens = ["milk", "Milk", " soy "];

        Assert.False(form.Validate().Any);
        var request = form.ToRequest();
        Assert.Equal(form.Id, request.Id); // a new item carries its id: a retried save is the same item
        Assert.Equal("Latte", request.Name);
        Assert.Equal(["milk", "soy"], request.Allergens);
        Assert.Equal([new SizeRequest("M", "Medium", 5.25m)], request.Sizes);
    }

    [Fact]
    public void An_existing_item_round_trips_and_a_change_alters_the_fingerprint()
    {
        var item = new Item(Guid.CreateVersion7(), Guid.CreateVersion7(), "Latte", null, TaxCategory.PreparedFoodAndDrink, Station.Bar, false, 190, ["milk"],
            [new MenuSizeDto("S", "Small", 4.50m)], [Guid.CreateVersion7()], [], null, true, null, null, false, 3);

        var form = ItemForm.From(item);
        var before = form.Fingerprint();

        Assert.Null(form.ToRequest().Id); // updates go to /items/{id}
        Assert.Equal(item.ModifierGroupIds, form.ToRequest().ModifierGroupIds);
        form.Sizes[0].Price = 4.75m;
        Assert.NotEqual(before, form.Fingerprint());
    }

    private static ItemForm Valid() => new()
    {
        CategoryId = Guid.CreateVersion7(),
        Name = "Latte",
        Sizes = [new SizeRow { SizeCode = "M", Name = "Medium", Price = 5.25m }],
    };
}
