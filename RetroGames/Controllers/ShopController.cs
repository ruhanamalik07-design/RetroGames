
using Humanizer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RetroGames.Data;
using RetroGames.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;
using Stripe;
using Stripe.Checkout;

namespace RetroGames.Controllers
{
    public class ShopController : Controller
    {
        private readonly ApplicationDbContext _context;

        // Configuration dependency needed to read Stripe Keys from appsettings.json or the secret key store

        private IConfiguration _configuration;

        // Connect to dB whenever this controller is used

        // This controller uses Dependency Injection - it requires a db connection when it is created

        public ShopController(ApplicationDbContext context, IConfiguration configuration)

        {

            _context = context;

            _configuration = configuration;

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
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Payment()
        {
            var order = HttpContext.Session.GetObject<Order>("Order");

            if (order == null ||
                order.CustomerId != User.Identity.Name ||
                order.OrderDetails == null ||
                order.OrderDetails.Count == 0)
            {
                return RedirectToAction("Checkout");
            }

            StripeConfiguration.ApiKey =
                _configuration["Stripe:SecretKey"];

            var options = new SessionCreateOptions
            {
                Mode = "payment",

                SuccessUrl = Url.Action(
                    "PaymentSuccess", "Shop", null, Request.Scheme)
                    + "?sessionId={CHECKOUT_SESSION_ID}",

                CancelUrl = Url.Action(
                    "ReviewOrder", "Shop", null, Request.Scheme),

                LineItems = order.OrderDetails.Select(item =>
                    new SessionLineItemOptions
                    {
                        Quantity = item.Quantity,

                        PriceData = new SessionLineItemPriceDataOptions
                        {
                            Currency = "cad",

                            UnitAmount = (long)Math.Round(item.Price * 100),

                            ProductData =
                                new SessionLineItemPriceDataProductDataOptions
                                {
                                    Name = _context.Products
                                        .Find(item.ProductId)!.Name
                                }
                        }
                    }).ToList()
            };

            var service = new SessionService();
            var session = service.Create(options);

            HttpContext.Session.SetString(
                "StripeSessionId", session.Id);

            return Redirect(session.Url);
        }

        [Authorize]
        public IActionResult PaymentSuccess(string sessionId)
        {
            var order = HttpContext.Session.GetObject<Order>("Order");

            var savedSessionId =
                HttpContext.Session.GetString("StripeSessionId");

            if (order == null ||
                order.CustomerId != User.Identity.Name ||
                string.IsNullOrEmpty(sessionId) ||
                sessionId != savedSessionId)
            {
                return RedirectToAction("Cart");
            }

            StripeConfiguration.ApiKey =
                _configuration["Stripe:SecretKey"];

            var service = new SessionService();
            var session = service.Get(sessionId);

            if (session.PaymentStatus != "paid" ||
                session.Currency != "cad" ||
                session.AmountTotal !=
                    (long)Math.Round(order.OrderTotal * 100))
            {
                return RedirectToAction("ReviewOrder");
            }

            var customerId = GetCustomerId();

            var cartItems = _context.Carts
                .Where(c => c.CustomerId == customerId)
                .ToList();

            _context.Orders.Add(order);
            _context.Carts.RemoveRange(cartItems);
            _context.SaveChanges();

            HttpContext.Session.Remove("Order");
            HttpContext.Session.Remove("StripeSessionId");
            HttpContext.Session.SetInt32("ItemCount", 0);

            return RedirectToAction("Details", "Orders", new
            {
                id = order.OrderId
            });
        }

        [Authorize]
        public IActionResult Confirmation(int id)
        {
            var order = _context.Orders
                .Include(o => o.OrderDetails)
                .SingleOrDefault(o =>
                    o.OrderId == id &&
                    o.CustomerId == User.Identity.Name);

            if (order == null)
            {
                return NotFound();
            }

            return View(order);
        }
    }
}