using Microsoft.AspNetCore.Mvc;
using PermissionManager.Authorization;

namespace SampleApi.Controllers;

public record Product(int Id, string Name, decimal Price);

/// <summary>
/// No attributes needed: every method lands in the permission list automatically
/// (Products.GetAll, Products.GetById, Products.Create, Products.Update, Products.Delete).
/// </summary>
[ApiController]
[Route("api/products")]
[PermissionGroup("Products")]
public class ProductsController : ControllerBase
{
    private static readonly List<Product> Products = new()
    {
        new(1, "Keyboard", 750m),
        new(2, "Mouse", 400m)
    };

    [HttpGet]
    [PermissionDisplay("List products")]
    public IEnumerable<Product> GetAll() => Products;

    [HttpGet("{id:int}")]
    [PermissionDisplay("View product")]
    public ActionResult<Product> GetById(int id)
    {
        var product = Products.FirstOrDefault(p => p.Id == id);
        if (product is null) return NotFound();
        return product;
    }

    [HttpPost]
    [PermissionDisplay("Add product")]
    public ActionResult<Product> Create(Product product)
    {
        lock (Products) Products.Add(product);
        return CreatedAtAction(nameof(GetById), new { id = product.Id }, product);
    }

    [HttpPut("{id:int}")]
    [PermissionDisplay("Update product")]
    public IActionResult Update(int id, Product product)
    {
        lock (Products)
        {
            var index = Products.FindIndex(p => p.Id == id);
            if (index < 0) return NotFound();
            Products[index] = product with { Id = id };
        }
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    [PermissionDisplay("Delete product", Description = "Deletes the product permanently")]
    public IActionResult Delete(int id)
    {
        lock (Products) Products.RemoveAll(p => p.Id == id);
        return NoContent();
    }
}
