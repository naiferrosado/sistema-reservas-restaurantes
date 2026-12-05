using Microsoft.EntityFrameworkCore;
using SistemaReservas.Models;

namespace SistemaReservas.Data
{
    public static class DbInitializer
    {
        public static void Initialize(ApplicationDbContext context)
        {
            context.Database.EnsureCreated();

            // Migración idempotente hacia 3FN para bases de datos existentes
            context.Database.ExecuteSqlRaw(@"
                CREATE TABLE IF NOT EXISTS ""Roles"" (
                    ""Id"" SERIAL PRIMARY KEY,
                    ""Name"" VARCHAR(50) NOT NULL UNIQUE
                );
                CREATE TABLE IF NOT EXISTS ""MenuCategories"" (
                    ""Id"" SERIAL PRIMARY KEY,
                    ""Name"" VARCHAR(80) NOT NULL UNIQUE
                );
                CREATE TABLE IF NOT EXISTS ""Tags"" (
                    ""Id"" SERIAL PRIMARY KEY,
                    ""Name"" VARCHAR(80) NOT NULL UNIQUE
                );
                CREATE TABLE IF NOT EXISTS ""Customers"" (
                    ""Id"" SERIAL PRIMARY KEY,
                    ""FullName"" VARCHAR(150) NOT NULL,
                    ""Email"" VARCHAR(150) NOT NULL UNIQUE,
                    ""Phone"" VARCHAR(40) NOT NULL DEFAULT '',
                    ""CreatedAt"" TIMESTAMP WITHOUT TIME ZONE NOT NULL DEFAULT NOW()
                );
                CREATE TABLE IF NOT EXISTS ""MenuItemTags"" (
                    ""MenuItemId"" INTEGER NOT NULL REFERENCES ""MenuItems""(""Id"") ON DELETE CASCADE,
                    ""TagId"" INTEGER NOT NULL REFERENCES ""Tags""(""Id"") ON DELETE CASCADE,
                    PRIMARY KEY (""MenuItemId"", ""TagId"")
                );

                INSERT INTO ""Roles"" (""Name"") VALUES
                    ('Administrador'),
                    ('Gerente / Encargado'),
                    ('Anfitrión / Recepcionista'),
                    ('Mesero / Personal de Sala')
                ON CONFLICT (""Name"") DO NOTHING;

                INSERT INTO ""MenuCategories"" (""Name"") VALUES
                    ('Entrantes'),
                    ('Platos Fuertes'),
                    ('Postres'),
                    ('Bebidas')
                ON CONFLICT (""Name"") DO NOTHING;

                -- 1. Normalizar Users (Role -> RoleId)
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'Users' AND column_name = 'Role') THEN
                        ALTER TABLE ""Users"" ADD COLUMN IF NOT EXISTS ""RoleId"" INTEGER NULL;
                        INSERT INTO ""Roles"" (""Name"")
                        SELECT DISTINCT TRIM(""Role"") FROM ""Users"" WHERE ""Role"" IS NOT NULL AND TRIM(""Role"") <> ''
                        ON CONFLICT (""Name"") DO NOTHING;

                        UPDATE ""Users"" u
                        SET ""RoleId"" = r.""Id""
                        FROM ""Roles"" r
                        WHERE LOWER(TRIM(u.""Role"")) = LOWER(r.""Name"") AND u.""RoleId"" IS NULL;

                        UPDATE ""Users"" SET ""RoleId"" = (SELECT ""Id"" FROM ""Roles"" WHERE ""Name"" = 'Anfitrión / Recepcionista' LIMIT 1)
                        WHERE ""RoleId"" IS NULL;

                        ALTER TABLE ""Users"" ALTER COLUMN ""RoleId"" SET NOT NULL;
                        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FK_Users_Roles_RoleId') THEN
                            ALTER TABLE ""Users"" ADD CONSTRAINT ""FK_Users_Roles_RoleId"" FOREIGN KEY (""RoleId"") REFERENCES ""Roles""(""Id"") ON DELETE RESTRICT;
                        END IF;
                        ALTER TABLE ""Users"" DROP COLUMN ""Role"";
                    END IF;
                END $$;

                -- 2. Normalizar MenuItems (Category -> CategoryId, Tags -> Tags + MenuItemTags)
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'MenuItems' AND column_name = 'Category') THEN
                        ALTER TABLE ""MenuItems"" ADD COLUMN IF NOT EXISTS ""CategoryId"" INTEGER NULL;
                        INSERT INTO ""MenuCategories"" (""Name"")
                        SELECT DISTINCT TRIM(""Category"") FROM ""MenuItems"" WHERE ""Category"" IS NOT NULL AND TRIM(""Category"") <> ''
                        ON CONFLICT (""Name"") DO NOTHING;

                        UPDATE ""MenuItems"" m
                        SET ""CategoryId"" = c.""Id""
                        FROM ""MenuCategories"" c
                        WHERE LOWER(TRIM(m.""Category"")) = LOWER(c.""Name"") AND m.""CategoryId"" IS NULL;

                        UPDATE ""MenuItems"" SET ""CategoryId"" = (SELECT ""Id"" FROM ""MenuCategories"" WHERE ""Name"" = 'Platos Fuertes' LIMIT 1)
                        WHERE ""CategoryId"" IS NULL;

                        ALTER TABLE ""MenuItems"" ALTER COLUMN ""CategoryId"" SET NOT NULL;
                        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FK_MenuItems_MenuCategories_CategoryId') THEN
                            ALTER TABLE ""MenuItems"" ADD CONSTRAINT ""FK_MenuItems_MenuCategories_CategoryId"" FOREIGN KEY (""CategoryId"") REFERENCES ""MenuCategories""(""Id"") ON DELETE RESTRICT;
                        END IF;
                        ALTER TABLE ""MenuItems"" DROP COLUMN ""Category"";
                    END IF;

                    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'MenuItems' AND column_name = 'Tags') THEN
                        INSERT INTO ""Tags"" (""Name"")
                        SELECT DISTINCT TRIM(tag_val)
                        FROM ""MenuItems"", LATERAL unnest(string_to_array(COALESCE(""Tags"", ''), ',')) AS tag_val
                        WHERE TRIM(tag_val) <> ''
                        ON CONFLICT (""Name"") DO NOTHING;

                        INSERT INTO ""MenuItemTags"" (""MenuItemId"", ""TagId"")
                        SELECT DISTINCT m.""Id"", t.""Id""
                        FROM ""MenuItems"" m
                        CROSS JOIN LATERAL unnest(string_to_array(COALESCE(m.""Tags"", ''), ',')) AS tag_val
                        JOIN ""Tags"" t ON LOWER(TRIM(tag_val)) = LOWER(t.""Name"")
                        WHERE TRIM(tag_val) <> ''
                        ON CONFLICT DO NOTHING;

                        ALTER TABLE ""MenuItems"" DROP COLUMN ""Tags"";
                    END IF;
                END $$;

                -- 3. Normalizar Reservations (CustomerName/Email/Phone -> Customers + CustomerId)
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'Reservations' AND column_name = 'CustomerEmail') THEN
                        ALTER TABLE ""Reservations"" ADD COLUMN IF NOT EXISTS ""CustomerId"" INTEGER NULL;

                        INSERT INTO ""Customers"" (""FullName"", ""Email"", ""Phone"", ""CreatedAt"")
                        SELECT DISTINCT ON (LOWER(TRIM(""CustomerEmail"")))
                            COALESCE(NULLIF(TRIM(""CustomerName""), ''), 'Cliente'),
                            LOWER(TRIM(""CustomerEmail"")),
                            COALESCE(TRIM(""CustomerPhone""), ''),
                            COALESCE(""CreatedAt"", NOW())
                        FROM ""Reservations""
                        WHERE ""CustomerEmail"" IS NOT NULL AND TRIM(""CustomerEmail"") <> ''
                        ORDER BY LOWER(TRIM(""CustomerEmail"")), ""Id"" DESC
                        ON CONFLICT (""Email"") DO NOTHING;

                        UPDATE ""Reservations"" r
                        SET ""CustomerId"" = c.""Id""
                        FROM ""Customers"" c
                        WHERE LOWER(TRIM(r.""CustomerEmail"")) = LOWER(c.""Email"") AND r.""CustomerId"" IS NULL;

                        ALTER TABLE ""Reservations"" ALTER COLUMN ""CustomerId"" SET NOT NULL;
                        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FK_Reservations_Customers_CustomerId') THEN
                            ALTER TABLE ""Reservations"" ADD CONSTRAINT ""FK_Reservations_Customers_CustomerId"" FOREIGN KEY (""CustomerId"") REFERENCES ""Customers""(""Id"") ON DELETE RESTRICT;
                        END IF;

                        ALTER TABLE ""Reservations"" DROP COLUMN IF EXISTS ""CustomerName"";
                        ALTER TABLE ""Reservations"" DROP COLUMN IF EXISTS ""CustomerEmail"";
                        ALTER TABLE ""Reservations"" DROP COLUMN IF EXISTS ""CustomerPhone"";
                    END IF;
                END $$;

                -- 4. Clave foránea en Notifications -> Reservations e índices únicos
                UPDATE ""Notifications"" n
                SET ""ReservationId"" = NULL
                WHERE ""ReservationId"" IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM ""Reservations"" r WHERE r.""Id"" = n.""ReservationId"");

                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FK_Notifications_Reservations_ReservationId') THEN
                        ALTER TABLE ""Notifications"" ADD CONSTRAINT ""FK_Notifications_Reservations_ReservationId""
                        FOREIGN KEY (""ReservationId"") REFERENCES ""Reservations""(""Id"") ON DELETE SET NULL;
                    END IF;
                END $$;

                CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Users_Email"" ON ""Users"" (""Email"");
                CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Reservations_ReservationCode"" ON ""Reservations"" (""ReservationCode"");
                CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Tables_RestaurantId_TableNumber"" ON ""Tables"" (""RestaurantId"", ""TableNumber"");
            ");

            // Asegurar usuarios iniciales con RoleId normalizado
            try
            {
                var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<string>();
                var rolesByName = context.Roles.ToDictionary(r => r.Name, r => r.Id);

                // Sembrar o actualizar administrador general inicial
                var adminUser = context.Users.FirstOrDefault(u => u.Email.ToLower() == "admin@sistemareservas.com");
                if (adminUser == null)
                {
                    adminUser = new User
                    {
                        Email = "admin@sistemareservas.com",
                        FullName = "Administrador General",
                        RoleId = rolesByName["Administrador"],
                        IsActive = true,
                        PasswordHash = hasher.HashPassword("admin@sistemareservas.com", "Admin123!"),
                        CreatedAt = DateTime.UtcNow
                    };
                    context.Users.Add(adminUser);
                }
                else
                {
                    adminUser.IsActive = true;
                }

                // Sembrar usuarios de prueba con roles operativos para validación
                if (!context.Users.Any(u => u.Email.ToLower() == "gerente@sistemareservas.com"))
                {
                    context.Users.Add(new User
                    {
                        Email = "gerente@sistemareservas.com",
                        FullName = "Carlos Encarnación (Gerente)",
                        RoleId = rolesByName["Gerente / Encargado"],
                        IsActive = true,
                        PasswordHash = hasher.HashPassword("gerente@sistemareservas.com", "Gerente123!"),
                        CreatedAt = DateTime.UtcNow
                    });
                }

                if (!context.Users.Any(u => u.Email.ToLower() == "recepcion@sistemareservas.com"))
                {
                    context.Users.Add(new User
                    {
                        Email = "recepcion@sistemareservas.com",
                        FullName = "Laura Méndez (Anfitriona)",
                        RoleId = rolesByName["Anfitrión / Recepcionista"],
                        IsActive = true,
                        PasswordHash = hasher.HashPassword("recepcion@sistemareservas.com", "Recepcion123!"),
                        CreatedAt = DateTime.UtcNow
                    });
                }

                if (!context.Users.Any(u => u.Email.ToLower() == "mesero@sistemareservas.com"))
                {
                    context.Users.Add(new User
                    {
                        Email = "mesero@sistemareservas.com",
                        FullName = "Miguel Batista (Personal Sala)",
                        RoleId = rolesByName["Mesero / Personal de Sala"],
                        IsActive = true,
                        PasswordHash = hasher.HashPassword("mesero@sistemareservas.com", "Mesero123!"),
                        CreatedAt = DateTime.UtcNow
                    });
                }

                context.SaveChanges();
            }
            catch
            {
                // Manejo preventivo si los usuarios ya están gestionados
            }

            if (context.Restaurants.Any())
            {
                return; // Ya fue inicializada
            }

            var r1 = new Restaurant
            {
                Name = "Mesón Colonial Quisqueya",
                Description = "Experiencia gastronómica dominicana de autor en el corazón de la Ciudad Colonial, fusionando recetas criollas ancestrales con alta cocina caribeña contemporánea.",
                Address = "Calle Las Damas 102, Ciudad Colonial, Santo Domingo",
                Phone = "+1 809 689 1234",
                Email = "contacto@mesoncolonial.do",
                CuisineType = "Cocina Dominicana de Autor & Criolla",
                OpeningTime = "12:00",
                ClosingTime = "23:30",
                ImageUrl = "https://images.unsplash.com/photo-1517248135467-4c7edcad34c4?auto=format&fit=crop&w=1200&q=80",
                Rating = 4.9,
                PriceRange = "$$$",
                TotalCapacity = 42
            };

            var r2 = new Restaurant
            {
                Name = "Boca Marina & Mar Caribe",
                Description = "Especialidades en pescados y mariscos frescos del Mar Caribe. Deck sobre el agua, brisa tropical y cocina marina dominicana de primer nivel.",
                Address = "Avenida España 45, Santo Domingo Este",
                Phone = "+1 809 598 7654",
                Email = "reservas@bocamarina.do",
                CuisineType = "Mariscos & Pescados Caribeños",
                OpeningTime = "12:00",
                ClosingTime = "23:00",
                ImageUrl = "https://images.unsplash.com/photo-1555396273-367ea4eb4db5?auto=format&fit=crop&w=1200&q=80",
                Rating = 4.8,
                PriceRange = "$$$$",
                TotalCapacity = 38
            };

            var r3 = new Restaurant
            {
                Name = "La Yola Grill & Lounge Piantini",
                Description = "Cortes de carne premium al carbón de leña criolla, parrilladas selectas y coctelería contemporánea en la zona más exclusiva del Distrito Nacional.",
                Address = "Avenida Gustavo Mejía Ricart 88, Piantini, Santo Domingo",
                Phone = "+1 829 450 3344",
                Email = "reservas@layolagrill.do",
                CuisineType = "Parrilla, Carnes & Lounge Criollo",
                OpeningTime = "13:00",
                ClosingTime = "00:00",
                ImageUrl = "https://images.unsplash.com/photo-1550966871-3ed3cdb5ed0c?auto=format&fit=crop&w=1200&q=80",
                Rating = 4.7,
                PriceRange = "$$$",
                TotalCapacity = 36
            };

            context.Restaurants.AddRange(r1, r2, r3);
            context.SaveChanges();

            // Mesas para Mesón Colonial Quisqueya
            var tablesR1 = new List<RestaurantTable>
            {
                new() { RestaurantId = r1.Id, TableNumber = 1, Capacity = 2, Location = "Patio Colonial", Status = "Disponible", PosX = 1, PosY = 1 },
                new() { RestaurantId = r1.Id, TableNumber = 2, Capacity = 2, Location = "Patio Colonial", Status = "Reservada", PosX = 2, PosY = 1 },
                new() { RestaurantId = r1.Id, TableNumber = 3, Capacity = 4, Location = "Patio Colonial", Status = "Disponible", PosX = 3, PosY = 1 },
                new() { RestaurantId = r1.Id, TableNumber = 4, Capacity = 4, Location = "Salón Los Frailes", Status = "Ocupada", PosX = 1, PosY = 2 },
                new() { RestaurantId = r1.Id, TableNumber = 5, Capacity = 6, Location = "Salón Los Frailes", Status = "Disponible", PosX = 2, PosY = 2 },
                new() { RestaurantId = r1.Id, TableNumber = 6, Capacity = 4, Location = "Salón Los Frailes", Status = "Disponible", PosX = 3, PosY = 2 },
                new() { RestaurantId = r1.Id, TableNumber = 7, Capacity = 8, Location = "Cava Virreinal VIP", Status = "Disponible", PosX = 1, PosY = 3 },
                new() { RestaurantId = r1.Id, TableNumber = 8, Capacity = 2, Location = "Balcón Histórico", Status = "Reservada", PosX = 2, PosY = 3 }
            };

            // Mesas para Boca Marina & Mar Caribe
            var tablesR2 = new List<RestaurantTable>
            {
                new() { RestaurantId = r2.Id, TableNumber = 1, Capacity = 2, Location = "Deck Sobre el Agua", Status = "Disponible", PosX = 1, PosY = 1 },
                new() { RestaurantId = r2.Id, TableNumber = 2, Capacity = 4, Location = "Deck Sobre el Agua", Status = "Disponible", PosX = 2, PosY = 1 },
                new() { RestaurantId = r2.Id, TableNumber = 3, Capacity = 4, Location = "Terraza Caribeña", Status = "Reservada", PosX = 3, PosY = 1 },
                new() { RestaurantId = r2.Id, TableNumber = 4, Capacity = 6, Location = "Terraza Caribeña", Status = "Disponible", PosX = 1, PosY = 2 },
                new() { RestaurantId = r2.Id, TableNumber = 5, Capacity = 4, Location = "Salón Náutico", Status = "Disponible", PosX = 2, PosY = 2 },
                new() { RestaurantId = r2.Id, TableNumber = 6, Capacity = 8, Location = "Salón Náutico", Status = "Ocupada", PosX = 3, PosY = 2 }
            };

            // Mesas para La Yola Grill & Lounge Piantini
            var tablesR3 = new List<RestaurantTable>
            {
                new() { RestaurantId = r3.Id, TableNumber = 1, Capacity = 2, Location = "Barra Lounge Piantini", Status = "Disponible", PosX = 1, PosY = 1 },
                new() { RestaurantId = r3.Id, TableNumber = 2, Capacity = 2, Location = "Barra Lounge Piantini", Status = "Reservada", PosX = 2, PosY = 1 },
                new() { RestaurantId = r3.Id, TableNumber = 3, Capacity = 4, Location = "Terraza Grill", Status = "Disponible", PosX = 3, PosY = 1 },
                new() { RestaurantId = r3.Id, TableNumber = 4, Capacity = 4, Location = "Terraza Grill", Status = "Disponible", PosX = 1, PosY = 2 },
                new() { RestaurantId = r3.Id, TableNumber = 5, Capacity = 6, Location = "Salón Ejecutivo VIP", Status = "Disponible", PosX = 2, PosY = 2 }
            };

            context.Tables.AddRange(tablesR1);
            context.Tables.AddRange(tablesR2);
            context.Tables.AddRange(tablesR3);
            context.SaveChanges();

            // Platos para Mesón Colonial Quisqueya (normalizados con CategoryId)
            var categoriesByName = context.MenuCategories.ToDictionary(c => c.Name, c => c.Id);

            var menuR1 = new List<MenuItem>
            {
                new() { RestaurantId = r1.Id, Name = "Croquetas de Chicharrón de Villa Mella", Description = "Crujientes croquetas artesanales rellenas de auténtico chicharrón criollo y emulsión ligera de mayochimi.", Price = 480.00m, CategoryId = categoriesByName["Entrantes"], ImageUrl = "https://images.unsplash.com/photo-1544025162-d76694265947?auto=format&fit=crop&w=600&q=80" },
                new() { RestaurantId = r1.Id, Name = "Ceviche Caribeño al Maracuyá", Description = "Dados de filete de dorado fresco marinados en cítricos y chinola, cilantro ancho, cebolla roja y tostones crujientes.", Price = 590.00m, CategoryId = categoriesByName["Entrantes"], ImageUrl = "https://images.unsplash.com/photo-1592417817098-8f3d6910985b?auto=format&fit=crop&w=600&q=80" },
                new() { RestaurantId = r1.Id, Name = "Chivo Liniero al Ron Dominicano", Description = "Chivo tierno macerado con orégano silvestre de Los Quemados, ají gustoso y reducción de ron dorado sobre chenchén sureño.", Price = 980.00m, CategoryId = categoriesByName["Platos Fuertes"], ImageUrl = "https://images.unsplash.com/photo-1558030006-450675393462?auto=format&fit=crop&w=600&q=80" },
                new() { RestaurantId = r1.Id, Name = "Sancocho de Siete Carnes de la Colonia", Description = "Tradicional caldo espeso criollo elaborado con siete carnes selectas, víveres frescos, mazorcas tiernas, arroz blanco y aguacate.", Price = 850.00m, CategoryId = categoriesByName["Platos Fuertes"], ImageUrl = "https://images.unsplash.com/photo-1534080564583-6be75777b70a?auto=format&fit=crop&w=600&q=80" },
                new() { RestaurantId = r1.Id, Name = "Majarete Cremoso con Canela y Coco Tostado", Description = "Postre tradicional de maíz tierno cocinado a fuego lento con leche de coco fresca, azúcar de caña y canela molida.", Price = 350.00m, CategoryId = categoriesByName["Postres"], ImageUrl = "https://images.unsplash.com/photo-1579372786545-d24232daf58c?auto=format&fit=crop&w=600&q=80" },
                new() { RestaurantId = r1.Id, Name = "Cóctel Quisqueya Libre Signature", Description = "Ron extra añejo dominicano, jarabe especiado de guarapo de caña, amargo de angostura y cítricos caribeños.", Price = 420.00m, CategoryId = categoriesByName["Bebidas"], ImageUrl = "https://images.unsplash.com/photo-1514362545857-3bc16c4c7d1b?auto=format&fit=crop&w=600&q=80" }
            };

            // Platos para Boca Marina & Mar Caribe
            var menuR2 = new List<MenuItem>
            {
                new() { RestaurantId = r2.Id, Name = "Empanaditas de Catibía de Cangrejo (4 uds)", Description = "Masa crujiente de yuca rellena de jaiba guisada al caldero con sofrito dominicano y salsa tártara criolla.", Price = 460.00m, CategoryId = categoriesByName["Entrantes"], ImageUrl = "https://images.unsplash.com/photo-1572695157366-5e585ab2b69f?auto=format&fit=crop&w=600&q=80" },
                new() { RestaurantId = r2.Id, Name = "Pescado Frito Estilo Boca Chica", Description = "Chillo caribeño entero y crujiente al sazón de ajo criollo y limón, servido con tostones verdes dorados y aguacate.", Price = 1150.00m, CategoryId = categoriesByName["Platos Fuertes"], ImageUrl = "https://images.unsplash.com/photo-1551183053-bf91a1d81141?auto=format&fit=crop&w=600&q=80" },
                new() { RestaurantId = r2.Id, Name = "Mofongo Relleno de Camarones al Ajillo", Description = "Plátano verde majado en pilón con chicharrón crujiente y ajo dorado, coronado con camarones en salsa criolla.", Price = 920.00m, CategoryId = categoriesByName["Platos Fuertes"], ImageUrl = "https://images.unsplash.com/photo-1604382354936-07c5d9983bd3?auto=format&fit=crop&w=600&q=80" },
                new() { RestaurantId = r2.Id, Name = "Dulce de Coco Tierno con Piña", Description = "Ralladura de coco tierno cocido lentamente con piña de Cotuí, canela en rama y un toque suave de ron blanco.", Price = 320.00m, CategoryId = categoriesByName["Postres"], ImageUrl = "https://images.unsplash.com/photo-1571877227200-a0d98ea607e9?auto=format&fit=crop&w=600&q=80" }
            };

            // Platos para La Yola Grill & Lounge Piantini
            var menuR3 = new List<MenuItem>
            {
                new() { RestaurantId = r3.Id, Name = "Queso Frito Dorado con Mermelada de Guayaba", Description = "Dados de queso de freír dominicano con costra crujiente, servidos con reducción agridulce de guayaba al ron añejo.", Price = 450.00m, CategoryId = categoriesByName["Entrantes"], ImageUrl = "https://images.unsplash.com/photo-1498654896293-37aacf113fd9?auto=format&fit=crop&w=600&q=80" },
                new() { RestaurantId = r3.Id, Name = "Churrasco Angus a la Leña (12 oz)", Description = "Corte angus certificado cocinado a la brasa con chimichurri de orégano de monte y yuca al mojo de ajo.", Price = 1450.00m, CategoryId = categoriesByName["Platos Fuertes"], ImageUrl = "https://images.unsplash.com/photo-1579871494447-9811cf80d66c?auto=format&fit=crop&w=600&q=80" },
                new() { RestaurantId = r3.Id, Name = "Parrillada Mixta Dominicana (Para 2)", Description = "Selección de churrasco, pechuga parrillera, longaniza artesanal del cibao, tostones crujientes y ensalada verde.", Price = 2200.00m, CategoryId = categoriesByName["Platos Fuertes"], ImageUrl = "https://images.unsplash.com/photo-1529193591184-b1d58069ecdd?auto=format&fit=crop&w=600&q=80" },
                new() { RestaurantId = r3.Id, Name = "Tres Leches Criollo al Ron Imperial", Description = "Bizcocho tradicional esponjoso embebido en mezcla de tres leches y ron gran reserva dominicano con merengue flameado.", Price = 380.00m, CategoryId = categoriesByName["Postres"], ImageUrl = "https://images.unsplash.com/photo-1563805042-7684c019e1cb?auto=format&fit=crop&w=600&q=80" }
            };

            context.MenuItems.AddRange(menuR1);
            context.MenuItems.AddRange(menuR2);
            context.MenuItems.AddRange(menuR3);
            context.SaveChanges();

            // Sembrar clientes normalizados y reservas iniciales representativas
            var c1 = new Customer { FullName = "Carlos Mendoza", Email = "carlos.mendoza@ejemplo.com", Phone = "+1 809 555 0142" };
            var c2 = new Customer { FullName = "Elena Navarro", Email = "elena.navarro@ejemplo.com", Phone = "+1 829 555 0198" };
            var c3 = new Customer { FullName = "Mariano Soto", Email = "mariano.soto@ejemplo.com", Phone = "+1 809 555 0183" };
            var c4 = new Customer { FullName = "Sofia Valenzuela", Email = "sofia.valenzuela@ejemplo.com", Phone = "+1 829 555 0165" };
            context.Customers.AddRange(c1, c2, c3, c4);
            context.SaveChanges();

            var today = DateTime.UtcNow.Date;
            var res1 = new Reservation
            {
                ReservationCode = "RES-1023-9842",
                RestaurantId = r1.Id,
                TableId = tablesR1[1].Id, // Mesa 2
                CustomerId = c1.Id,
                ReservationDate = today,
                ReservationTime = "20:30",
                PartySize = 2,
                SpecialRequests = "Mesa en patio colonial para aniversario.",
                Status = "Confirmada",
                AdminNotes = "Asignada mesa con ambientación especial.",
                CreatedAt = today.AddDays(-1).AddHours(14)
            };

            var res2 = new Reservation
            {
                ReservationCode = "RES-1023-8731",
                RestaurantId = r1.Id,
                TableId = tablesR1[3].Id, // Mesa 4
                CustomerId = c2.Id,
                ReservationDate = today,
                ReservationTime = "14:00",
                PartySize = 4,
                SpecialRequests = "Uno de los comensales requiere sancocho sin gluten.",
                Status = "Confirmada",
                AdminNotes = "Informado al chef ejecutivo.",
                CreatedAt = today.AddDays(-2).AddHours(10)
            };

            var res3 = new Reservation
            {
                ReservationCode = "RES-1024-5619",
                RestaurantId = r1.Id,
                TableId = tablesR1[4].Id, // Mesa 5
                CustomerId = c3.Id,
                ReservationDate = today.AddDays(1),
                ReservationTime = "21:00",
                PartySize = 5,
                SpecialRequests = "Cena de negocios corporativa.",
                Status = "Pendiente",
                CreatedAt = today.AddHours(2)
            };

            var res4 = new Reservation
            {
                ReservationCode = "RES-1023-3310",
                RestaurantId = r2.Id,
                TableId = tablesR2[2].Id,
                CustomerId = c4.Id,
                ReservationDate = today,
                ReservationTime = "21:30",
                PartySize = 4,
                SpecialRequests = "Celebración familiar frente al mar.",
                Status = "Confirmada",
                CreatedAt = today.AddDays(-1)
            };

            context.Reservations.AddRange(res1, res2, res3, res4);
            context.SaveChanges();

            // Notificaciones de prueba con diseno corporativo
            context.Notifications.Add(new NotificationLog
            {
                ReservationId = res1.Id,
                RecipientEmail = c1.Email,
                RecipientName = c1.FullName,
                Subject = "Reserva Aprobada en Mesón Colonial Quisqueya — Código: RES-1023-9842",
                BodyHtml = $@"<!DOCTYPE html>
<html lang='es'>
<head><meta charset='utf-8'/><style>body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif; background-color: #F8FAFC; margin: 0; padding: 24px; color: #0F172A; }} .card {{ max-width: 580px; margin: 0 auto; background: #FFFFFF; border-radius: 12px; overflow: hidden; border: 1px solid #E2E8F0; }} .header {{ background: #1B365D; padding: 28px; text-align: center; color: #FFFFFF; }} .content {{ padding: 28px; }} .code-box {{ text-align: center; border: 2px dashed #CBD5E1; border-radius: 8px; padding: 16px; margin: 20px 0; background: #F8FAFC; }} .code-value {{ font-size: 24px; font-weight: 800; color: #1B365D; letter-spacing: 0.08em; font-family: monospace; }}</style></head>
<body><div class='card'><div class='header'><div style='font-size:12px;text-transform:uppercase;letter-spacing:0.08em;opacity:0.8;'>Mesón Colonial Quisqueya</div><h1 style='font-size:20px;margin:8px 0 0;'>Reserva Confirmada</h1></div><div class='content'><p>Hola, <strong>{c1.FullName}</strong></p><p>Tu solicitud de reserva ha sido aprobada con éxito.</p><div class='code-box'><div style='font-size:11px;font-weight:700;color:#64748B;text-transform:uppercase;'>Código Oficial</div><div class='code-value'>RES-1023-9842</div></div><p><strong>Mesa asignada:</strong> Mesa 2 (Patio Colonial) &bull; 2 personas</p><p><strong>Fecha y Hora:</strong> {res1.ReservationDate:dd/MM/yyyy} a las {res1.ReservationTime} hrs</p></div></div></body></html>",
                Status = "Enviado",
                SentAt = DateTime.UtcNow.AddMinutes(-30)
            });

            context.SaveChanges();
        }
    }
}
