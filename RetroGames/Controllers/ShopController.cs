using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RetroGames.Data;
using RetroGames.Models;
using Stripe;
using Stripe.Checkout;

namespace RetroGames.Controllers
{
    public class ShopController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IConfiguration _configuration;

        public ShopController(
            ApplicationDbContext context,
            IConfiguration configuration)
        {
            _context = context;
            _configuration = configuration;
        }

        public IActionResult Index()
        {
            var categories = _context.Categories
                .OrderBy(c => c.Name)
                .ToList();

            return View(categories);
        }

        public IActionResult Browse(int id)
        {
            var products = _context.Products
                .Where(p => p.CategoryId == id)
                .OrderBy(p => p.Name)
                .ToList();

            return View(products);
        }

        [HttpPost]
        public IActionResult AddToCart(
            int ProductId, int Quantity)
        {
            var product = _context.Products.Find(ProductId);

            if (product == null || Quantity < 1)
            {
                return BadRequest();
            }

            var customerId = GetCustomerId();

            var cartItem = _context.Carts.SingleOrDefault(
                c => c.ProductId == ProductId
                && c.CustomerId == customerId);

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

            HttpContext.Session.SetInt32(
                "ItemCount", itemCount);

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

            return HttpContext.Session
                .GetString("CustomerId")!;
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult RemoveFromCart(int id)
        {
            var customerId = GetCustomerId();

            var cartItem = _context.Carts
                .SingleOrDefault(c => c.Id == id
                && c.CustomerId == customerId);

            if (cartItem != null)
            {
                _context.Carts.Remove(cartItem);
                _context.SaveChanges();
            }

            return RedirectToAction("Cart");
        }

        // GET: /Shop/Checkout
        [Authorize]
        public IActionResult Checkout()
        {
            var customerId = GetCustomerId();

            if (!_context.Carts.Any(
                c => c.CustomerId == customerId))
            {
                return RedirectToAction("Cart");
            }

            return View(new Order());
        }

        // POST: /Shop/Checkout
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
            order.CustomerId = User.Identity!.Name!;

            order.OrderTotal = cartItems.Sum(
                c => c.Quantity * c.Price);

            ModelState.Remove("CustomerId");

            if (!ModelState.IsValid)
            {
                return View(order);
            }

            order.OrderDetails = cartItems.Select(
                c => new OrderDetail
                {
                    ProductId = c.ProductId,
                    Quantity = c.Quantity,
                    Price = c.Price
                }).ToList();

            HttpContext.Session.SetObject("Order", order);

            return RedirectToAction("Payment");
        }

        // GET: /Shop/Payment
        [Authorize]
        public IActionResult Payment()
        {
            var order = HttpContext.Session
                .GetObject<Order>("Order");

            if (order == null ||
                order.CustomerId != User.Identity!.Name)
            {
                return RedirectToAction("Checkout");
            }

            ViewBag.Total = order.OrderTotal;

            ViewBag.PublishableKey = _configuration
                .GetSection("Stripe")["PublishableKey"];

            return View();
        }

        // POST: /Shop/ProcessPayment
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ProcessPayment()
        {
            var order = HttpContext.Session
                .GetObject<Order>("Order");

            if (order == null ||
                order.CustomerId != User.Identity!.Name ||
                order.OrderDetails == null ||
                order.OrderDetails.Count == 0)
            {
                return RedirectToAction("Checkout");
            }

            var orderTotal = order.OrderTotal;

            StripeConfiguration.ApiKey = _configuration
                .GetSection("Stripe")["SecretKey"];

            var options = new SessionCreateOptions
            {
                AllowedPaymentMethodTypes = new List<string>
                {
                    "card"
                },

                LineItems = new List<SessionLineItemOptions>
                {
                    new SessionLineItemOptions
                    {
                        Quantity = 1,

                        PriceData =
                            new SessionLineItemPriceDataOptions
                            {
                                UnitAmount =
                                    (long)Math.Round(orderTotal * 100),

                                Currency = "cad",

                                ProductData =
                                    new SessionLineItemPriceDataProductDataOptions
                                    {
                                        Name = "Retro Video Game Store Purchase"
                                    }
                            }
                    }
                },

                Mode = "payment",

                SuccessUrl = "https://" + Request.Host
                    + "/Shop/SaveOrder?sessionId={CHECKOUT_SESSION_ID}",

                CancelUrl = "https://" + Request.Host
                    + "/Shop/Cart"
            };

            var service = new SessionService();

            var session = service.Create(options);

            HttpContext.Session.SetString(
                "StripeSessionId", session.Id);

            Response.Headers.Location = session.Url;

            return new StatusCodeResult(303);
        }

        // GET: /Shop/SaveOrder
        [Authorize]
        public IActionResult SaveOrder(string sessionId)
        {
            var order = HttpContext.Session
                .GetObject<Order>("Order");

            var savedSessionId = HttpContext.Session
                .GetString("StripeSessionId");

            if (order == null ||
                order.CustomerId != User.Identity!.Name ||
                string.IsNullOrEmpty(sessionId) ||
                sessionId != savedSessionId)
            {
                return RedirectToAction("Cart");
            }

            StripeConfiguration.ApiKey = _configuration
                .GetSection("Stripe")["SecretKey"];

            var service = new SessionService();

            var session = service.Get(sessionId);

            if (session.PaymentStatus != "paid" ||
                session.Currency != "cad" ||
                session.AmountTotal !=
                    (long)Math.Round(order.OrderTotal * 100))
            {
                return RedirectToAction("Payment");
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

            return RedirectToAction(
                "Details",
                "Orders",
                new { id = order.OrderId });
        }
    }
}