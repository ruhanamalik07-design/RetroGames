using System.ComponentModel.DataAnnotations;

namespace RetroGames.Models
{
    public class OrderDetail
    {
        public int OrderDetailId { get; set; }

        [Required]
        public int Quantity { get; set; }

        [Required]
        public double Price { get; set; }

        // Foreign key
        [Required]
        public int OrderId { get; set; }

        // Foreign key
        [Required]
        public int ProductId { get; set; }

        // Parent references
        public Order? Order { get; set; }

        public Product? Product { get; set; }
    }
}