using System.Collections.Generic;
using System.Numerics;

namespace ShippingCompany.Core;

public static class MoneyExtensions
{
    extension(Money money)
    {
        public bool IsFree => money.Amount == 0;

        public Money Discount(int percent) => money.Amount * (100 - percent) / 100;

        public static Money operator *(Money a, int times) => new(a.Amount * times);

        public static Money FromCents(int cents) => new(cents / 100m);
    }

    extension<T>(IEnumerable<T> items) where T : IAdditionOperators<T, T, T>, IAdditiveIdentity<T, T>
    {
        public T Total()
        {
            T total = T.AdditiveIdentity;
            foreach (T item in items)
            {
                total += item;
            }

            return total;
        }
    }
}
