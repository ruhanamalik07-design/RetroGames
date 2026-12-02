
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RetroGames.Data;
using RetroGames.Models;

namespace RetroGames.Controllers
{
    public class ShopController : Controller
    {
        private readonly ApplicationDbContext _context;

        public ShopController(ApplicationDbContext context)
        {
            _context = context;
        }

        public IActionResult Index()
        {
            var categories = _context.Categories
                .OrderBy(c => c.Name).ToList();

            return View(categories);
        }

        public IActionResult Browse(int id)
        {
            var products = _context.Products
                .Where(p => p.CategoryId == id)
                .OrderBy(p => p.Name).ToList();

            return View(products);
        }

        [HttpPost]
        public IActionResult AddToCart(int ProductId, int Quantity)
        {
            var product = _context.Products.Find(ProductId);

            if (product == null || Quantity < 1)
            {
                return BadRequest();
            }

            var customerId = GetCustomerId();

            var cartItem = _context.Carts.SingleOrDefault(
                c => c.ProductId == ProductId &&
                c.CustomerId == customerId);

            if (cartItem != null)
            {
                cartItem.Quantity += Quantity;
                _context.Update(cartItem);
            }
            else
            {
                var cart = new Cart
                {
                    ProductId = ProductId,
                    Quantity = Quantity,
                    Price = product.Price,
                    CustomerId = customerId,
                    DateCreated = DateTime.Now
                };

                _context.Carts.Add(cart);
            }

            _context.SaveChanges();

            return RedirectToAction("Cart");
        }

        public IActionResult Cart()
        {
            var customerId = GetCustomerId();

            var cartItems = _context.Carts
                .Include(c => c.Product)
                .Where(c => c.CustomerId == customerId)
                .ToList();

            var itemCount = cartItems.Sum(c => c.Quantity);

            HttpContext.Session.SetInt32("ItemCount", itemCount);

            return View(cartItems);
        }

        private string GetCustomerId()
        {
            if (HttpContext.Session.GetString("CustomerId") == null)
            {
                var customerId = Guid.NewGuid().ToString();

                HttpContext.Session.SetString(
                    "CustomerId", customerId);
            }

            return HttpContext.Session.GetString("CustomerId")!;
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult RemoveFromCart(int id)
        {
            var customerId = GetCustomerId();

            var cartItem = _context.Carts.SingleOrDefault(
                c => c.Id == id &&
                c.CustomerId == customerId);

            if (cartItem != null)
            {
                _context.Carts.Remove(cartItem);
                _context.SaveChanges();
            }

            return RedirectToAction("Cart");
        }

        [Authorize]
        [HttpGet]
        public IActionResult Checkout()
        {
            var customerId = GetCustomerId();

            if (!_context.Carts.Any(
                c => c.CustomerId == customerId))
            {
                return RedirectToAction("Cart");
            }

            return View();
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Checkout(
            [Bind("FirstName,LastName,Address,City,Province,PostalCode,Phone")]
            Order order)
        {
            var customerId = GetCustomerId();

            var cartItems = _context.Carts
                .Where(c => c.CustomerId == customerId)
                .ToList();

            if (cartItems.Count == 0)
            {
                return RedirectToAction("Cart");
            }

            order.OrderDate = DateTime.Now;
            order.CustomerId = User.Identity.Name!;
            order.OrderTotal = cartItems.Sum(
                c => c.Quantity * c.Price);

            ModelState.Remove("CustomerId");

            if (!ModelState.IsValid)
            {
                return View(order);
            }

            order.OrderDetails = cartItems.Select(c =>
                new OrderDetail
                {
                    ProductId = c.ProductId,
                    Quantity = c.Quantity,
                    Price = c.Price
                }).ToList();

            HttpContext.Session.SetObject("Order", order);

            return RedirectToAction("ReviewOrder");
        }

        [Authorize]
        public IActionResult ReviewOrder()
        {
            var order = HttpContext.Session
                .GetObject<Order>("Order");

            if (order == null ||
                order.CustomerId != User.Identity.Name)
            {
                return RedirectToAction("Checkout");
            }

            return View(order);
        }
    }
}