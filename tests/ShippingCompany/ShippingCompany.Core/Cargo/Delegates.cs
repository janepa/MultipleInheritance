namespace ShippingCompany.Core;

public delegate TResult Handler<in T, out TResult>(T item, int count = 1) where T : Vessel;

public delegate void Change<T>(scoped ref T item, in int by);
