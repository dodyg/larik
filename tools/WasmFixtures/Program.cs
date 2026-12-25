// Printed as base64, so that no console changes a character on the way.
System.Console.WriteLine("FIXTURE " + System.Convert.ToBase64String(
    System.Text.Encoding.UTF8.GetBytes(Larik.Fixtures.ProtocolFixtures.Produce())));
